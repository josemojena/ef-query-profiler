using System.Collections.Immutable;
using System.Security.Cryptography;
using EFQueryProfiler.Analysis;
using EFQueryProfiler.Storage;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Routing;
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
    private readonly List<RecordedOperation> _operations = [];
    private readonly Dictionary<QueryProfiler.OperationScope, int> _scopes = [];
    private readonly Dictionary<Guid, int> _lastOperation = [];
    private int _unrecorded;
    private bool _completed;

    public string Token { get; } = NewToken();
    public long StartedAt { get; } = time.GetUtcNow().ToUnixTimeMilliseconds();
    public string? ParentToken { get; init; }

    public static string NewToken() => Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(3));

    private double ElapsedMs => time.GetElapsedTime(_startTimestamp).TotalMilliseconds;

    /// <summary>
    /// Where the app's code was when EF Core opened a connection. Opening a physical connection
    /// awaits the network, so the command that follows may no longer have the app's code on its stack.
    /// </summary>
    public void ConnectionOpening(Guid connectionId, CallSite? site)
    {
        lock (_lock)
        {
            if (site is null)
                _openedFrom.Remove(connectionId);
            else
                _openedFrom[connectionId] = site;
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
        QueryProfiler.OperationScope? scope = null)
    {
        var startMs = ElapsedMs;
        lock (_lock)
        {
            if (_completed)
                return;
            _openedFrom.Remove(connectionId, out var openedFrom);
            site ??= openedFrom;
            if (_commands.Count >= limits.QueriesPerProfile)
            {
                _unrecorded++;
                return;
            }
            _indexById[id] = _commands.Count;
            _commands.Add(new RecordedCommand(text, commandMethod, source, startMs)
            {
                Origin = site?.Origin,
                Operation = OperationOf(text, source, connectionId, site, scope),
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
                _commands[index] = update(_commands[index]);
        }
    }

    public Profile Complete(HttpContext context, ProfileOutcome outcome)
    {
        var durationMs = ElapsedMs;
        var (commands, operations, unrecorded) = Close();
        var queries = commands.Select((command, i) => command.ToQueryRecord($"q_{i + 1}", OperationId(command.Operation))).ToImmutableArray();
        var operationRecords = operations
            .Select((operation, index) => operation.ToRecord(OperationId(index)!, [.. queries.Where(q => q.OpId == OperationId(index))]))
            .ToImmutableArray();

        var endpoint = context.GetEndpoint();
        var route = (endpoint as RouteEndpoint)?.RoutePattern.RawText;
        var action = endpoint?.Metadata.GetMetadata<ControllerActionDescriptor>();

        return new Profile
        {
            Token = Token,
            ParentToken = ParentToken,
            Kind = kind,
            Request = new RequestInfo(
                method,
                url,
                route is null ? null : "/" + route.TrimStart('/'),
                action is null ? null : $"{action.ControllerTypeInfo.Name}.{action.ActionName}"),
            Response = outcome == ProfileOutcome.Completed ? new ResponseInfo(context.Response.StatusCode) : null,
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

    private (RecordedCommand[] Commands, RecordedOperation[] Operations, int Unrecorded) Close()
    {
        lock (_lock)
        {
            _completed = true;
            return ([.. _commands], [.. _operations], _unrecorded);
        }
    }
}
