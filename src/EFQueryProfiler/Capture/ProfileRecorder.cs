using System.Collections.Immutable;
using System.Security.Cryptography;
using EFQueryProfiler.Analysis;
using EFQueryProfiler.Storage;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace EFQueryProfiler.Capture;

internal sealed class ProfileRecorder(ProfileKind kind, string method, string url, ProfileLimits limits, TimeProvider time)
{
    private static readonly FrameworkInfo Framework = new("aspnetcore", Environment.Version.ToString());

    private readonly long _startTimestamp = time.GetTimestamp();
    private readonly Lock _lock = new();
    private readonly List<RecordedCommand> _commands = [];
    private readonly Dictionary<Guid, int> _indexById = [];
    private readonly Dictionary<Guid, CallSite> _openedFrom = [];
    private readonly Dictionary<DbContext, CallSite> _savingFrom = new(ReferenceEqualityComparer.Instance);
    private readonly List<RecordedOperation> _operations = [];
    private readonly Dictionary<QueryProfiler.OperationScope, int> _scopes = [];
    private readonly Dictionary<Guid, int> _lastOperation = [];
    private readonly List<(Guid Command, Type? Context)> _openReaders = [];
    private readonly HashSet<Exception> _executionErrors = new(ReferenceEqualityComparer.Instance);
    private int _executionsCancelled;
    private int _unrecorded;
    private int _changes;
    private bool _completed;

    public string Token { get; } = NewToken();

    /// <summary>A startup profile is a script's until the app serves; a burst outside requests is named by its first line.</summary>
    public ProfileKind Kind { get; set; } = kind;
    public string Url { get; set; } = url;
    public long StartedAt { get; } = time.GetUtcNow().ToUnixTimeMilliseconds();
    public string? ParentToken { get; init; }

    /// <summary>The panel may run the profile's reads again to measure them: <see cref="QueryProfilerOptions.MeasurePlans"/>.</summary>
    public bool Measures { get; init; }

    public static string NewToken() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(3));

    public double ElapsedMs => time.GetElapsedTime(_startTimestamp).TotalMilliseconds;

    /// <summary>
    /// Where the app's code was when EF Core opened a connection. Opening a physical connection
    /// awaits the network, so the command that follows may no longer have the app's code on its stack.
    /// </summary>
    public void ConnectionOpening(Guid connectionId, CallSite? site)
    {
        lock (_lock)
        {
            // A connection opened for a transaction or by the app itself is not opened for the next command.
            if (site is null or { OnDatabase: true })
                _openedFrom.Remove(connectionId);
            else
                _openedFrom[connectionId] = site;
        }
    }

    /// <summary>
    /// Where the app called SaveChanges. Its commands run after an await of EF Core's own, without
    /// the app's code on their stack, and the connection may already be open, as in a transaction.
    /// A synchronous call, or SQLite, keeps that code on the stack of every command: still one call.
    /// </summary>
    public void SaveChangesStarting(DbContext context, CallSite? site)
    {
        lock (_lock)
        {
            if (site is null)
                _savingFrom.Remove(context);
            else
                _savingFrom[context] = site;
        }
    }

    /// <summary>EF Core closes the connection it opened once a query or SaveChanges is done with it.</summary>
    public void ConnectionClosed(Guid connectionId)
    {
        lock (_lock)
        {
            _openedFrom.Remove(connectionId);
            _lastOperation.Remove(connectionId);
        }
    }

    public void BeginCommand(
        Guid id,
        CommandText text,
        DbCommandMethod commandMethod,
        CommandSource source,
        Guid connectionId = default,
        CallSite? site = null,
        QueryProfiler.OperationScope? scope = null,
        DbContext? context = null,
        double? startMs = null)
    {
        startMs ??= ElapsedMs;
        lock (_lock)
        {
            if (_completed)
                return;
            _openedFrom.Remove(connectionId, out var openedFrom);
            if (source == CommandSource.SaveChanges && context is not null && _savingFrom.TryGetValue(context, out var saving))
            {
                site = saving;
                // The next batches of the same SaveChanges join its operation through the connection.
                _savingFrom[context] = saving with { Action = null };
            }
            site ??= openedFrom;
            if (_commands.Count >= limits.QueriesPerProfile)
            {
                _unrecorded++;
                return;
            }
            _changes++;
            _indexById[id] = _commands.Count;
            _commands.Add(new RecordedCommand(text, commandMethod, source, startMs.Value)
            {
                Origin = site?.Origin,
                Operation = OperationOf(text, source, connectionId, site, scope),
                Context = context?.GetType(),
                Model = context?.Model,
                Provider = context?.Database.ProviderName,
            });
        }
    }

    private int? OperationOf(CommandText text, CommandSource source, Guid connectionId, CallSite? site, QueryProfiler.OperationScope? scope)
    {
        int index;
        if (scope is not null)
        {
            if (!_scopes.TryGetValue(scope, out index))
                _scopes[scope] = index = Add(new RecordedOperation(null, scope.Name, site?.Origin));
        }
        else if (site?.Action is { } action)
        {
            index = Add(new RecordedOperation(source == CommandSource.SaveChanges ? null : SqlShape.MainTable(text.Sql), action, site.Origin));
        }
        // No stack: EF Core went on with the call it was making on this connection, as with the
        // second command of a split query or another batch of SaveChanges.
        else if (!_lastOperation.TryGetValue(connectionId, out index))
        {
            return null;
        }
        _lastOperation[connectionId] = index;
        return index;

        int Add(RecordedOperation operation)
        {
            _operations.Add(operation);
            return _operations.Count - 1;
        }
    }

    public void UpdateCommand(Guid id, Func<RecordedCommand, RecordedCommand> update)
    {
        lock (_lock)
        {
            if (!_completed && _indexById.TryGetValue(id, out var index))
            {
                _commands[index] = update(_commands[index]);
                _changes++;
            }
        }
    }

    /// <summary>The app is now enumerating this query's rows, which EF Core reads one by one.</summary>
    public void ReaderOpened(Guid commandId, Type? context)
    {
        lock (_lock)
            _openReaders.Add((commandId, context));
    }

    /// <summary>
    /// A query that failed before giving a reader. EF Core then reports the same failure again
    /// as a query that stopped, which must not fall on a reader still open around it.
    /// </summary>
    public void FailedToExecute(DbCommandMethod commandMethod, CommandSource source, Exception? exception)
    {
        if (commandMethod != DbCommandMethod.ExecuteReader || source == CommandSource.SaveChanges)
            return;
        lock (_lock)
        {
            if (exception is null)
                _executionsCancelled++;
            else
                _executionErrors.Add(exception);
        }
    }

    /// <summary>EF Core stopped reading a query's rows. It names the context type, not the reader.</summary>
    public void ReadingStopped(Type context, QueryOutcome outcome, Exception? exception)
    {
        lock (_lock)
        {
            if (exception is null ? TakeCancelledExecution() : _executionErrors.Remove(exception))
                return;
            var readers = _openReaders.Where(reader => reader.Context == context).ToList();
            foreach (var (command, _) in readers)
            {
                if (_completed || !_indexById.TryGetValue(command, out var index))
                    continue;
                // With several readers open the failure cannot be pinned on one: their rows become unknown.
                _commands[index] = readers.Count == 1
                    ? _commands[index] with { ReadInterrupted = true, Outcome = outcome, Error = exception is null ? null : RecordError.From(exception) }
                    : _commands[index] with { ReadInterrupted = true };
            }
        }
    }

    private bool TakeCancelledExecution()
    {
        if (_executionsCancelled == 0)
            return false;
        _executionsCancelled--;
        return true;
    }

    public void ReaderClosed(Guid commandId, ReaderEnd end)
    {
        lock (_lock)
        {
            _openReaders.RemoveAll(reader => reader.Command == commandId);
            _changes++;
            if (!_completed && _indexById.TryGetValue(commandId, out var index))
                _commands[index] = _commands[index] with
                {
                    Rows = _commands[index].ReadInterrupted ? null : end.Rows,
                    ChangedRows = end.ChangedRows,
                    Buffered = end.Buffered,
                };
        }
    }

    /// <summary>A command has not ended, or the app still reads its rows.</summary>
    public bool Running
    {
        get
        {
            lock (_lock)
                return _openReaders.Count > 0 || _commands.Exists(command => command.DurationMs is null);
        }
    }

    public bool Empty
    {
        get
        {
            lock (_lock)
                return _commands.Count == 0 && _operations.Count == 0 && _unrecorded == 0;
        }
    }

    /// <summary>The app's line that ran the first operation or query, as <c>src/Jobs/Cleanup.cs:12</c>.</summary>
    public string? FirstLine()
    {
        lock (_lock)
        {
            var frame = _operations.Select(operation => operation.Origin).Concat(_commands.Select(command => command.Origin)).FirstOrDefault(origin => origin is not null);
            return frame is null ? null : $"{frame.File}:{frame.Line}";
        }
    }

    /// <summary>Grows with each command, row count or reader EF Core reports: a snapshot is due when it changed.</summary>
    public int Changes
    {
        get
        {
            lock (_lock)
                return _changes;
        }
    }

    public Profile Complete(ProfileOutcome outcome) => Complete(null, outcome);

    /// <summary>What it recorded so far, as a running profile; it goes on recording.</summary>
    public Profile Snapshot() => Build(null, ProfileOutcome.Running, Read(complete: false));

    public Profile Complete(HttpContext? context, ProfileOutcome outcome) => Build(context, outcome, Read(complete: true));

    private Profile Build(HttpContext? context, ProfileOutcome outcome, (RecordedCommand[] Commands, RecordedOperation[] Operations, int Unrecorded) recorded)
    {
        var durationMs = ElapsedMs;
        var (commands, operations, unrecorded) = recorded;
        var queries = commands.Select((command, i) => command.ToQueryRecord($"q_{i + 1}", OperationId(command.Operation), Measures)).ToImmutableArray();
        var operationRecords = operations
            .Select((operation, index) => operation.ToRecord(OperationId(index)!, [.. queries.Where(q => q.OpId == OperationId(index))]))
            .ToImmutableArray();

        var endpoint = context?.GetEndpoint();
        var route = (endpoint as RouteEndpoint)?.RoutePattern.RawText;
        var action = endpoint?.Metadata.GetMetadata<ControllerActionDescriptor>();

        return new Profile
        {
            Token = Token,
            ParentToken = ParentToken,
            Kind = Kind,
            Request = new RequestInfo(
                method,
                Url,
                route is null ? null : "/" + route.TrimStart('/'),
                action is null ? null : $"{action.ControllerTypeInfo.Name}.{action.ActionName}"),
            Response = context is not null && outcome == ProfileOutcome.Completed ? new ResponseInfo(context.Response.StatusCode) : null,
            Outcome = outcome,
            StartedAt = StartedAt,
            DurationMs = Math.Round(durationMs, 2),
            Framework = Framework,
            Operations = operationRecords,
            Queries = queries,
            Summary = new ProfileSummary(
                queries.Length,
                Math.Round(QueryTime.Busy(queries), 2),
                operationRecords.Length,
                queries.Count(query => query.Error is not null),
                unrecorded > 0 ? unrecorded : null),
        };
    }

    private static string? OperationId(int? index) => index is { } i ? $"op_{i + 1}" : null;

    private (RecordedCommand[] Commands, RecordedOperation[] Operations, int Unrecorded) Read(bool complete)
    {
        lock (_lock)
        {
            _completed |= complete;
            return ([.. _commands], [.. _operations], _unrecorded);
        }
    }
}
