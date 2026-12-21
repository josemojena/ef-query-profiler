using System.Collections.Immutable;
using System.Security.Cryptography;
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
    private readonly Dictionary<Guid, OriginFrame> _openedFrom = [];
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
    public void ConnectionOpening(Guid connectionId, OriginFrame? origin)
    {
        lock (_lock)
        {
            if (origin is null)
                _openedFrom.Remove(connectionId);
            else
                _openedFrom[connectionId] = origin;
        }
    }

    public void BeginCommand(
        Guid id, CommandText text, DbCommandMethod commandMethod, CommandSource source, Guid connectionId = default, OriginFrame? origin = null)
    {
        var startMs = ElapsedMs;
        lock (_lock)
        {
            if (_completed)
                return;
            _openedFrom.Remove(connectionId, out var openedFrom);
            var command = new RecordedCommand(text, commandMethod, source, startMs) { Origin = origin ?? openedFrom };
            if (_commands.Count >= limits.QueriesPerProfile)
            {
                _unrecorded++;
                return;
            }
            _indexById[id] = _commands.Count;
            _commands.Add(command);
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
        var (commands, unrecorded) = Close();
        var queries = commands.Select((command, i) => command.ToQueryRecord($"q_{i + 1}")).ToImmutableArray();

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
            Queries = queries,
            Summary = new ProfileSummary(
                queries.Length,
                Math.Round(QueryTime.Busy(queries), 2),
                OperationCount: 0,
                queries.Count(query => query.Error is not null),
                unrecorded > 0 ? unrecorded : null),
        };
    }

    private (RecordedCommand[] Commands, int Unrecorded) Close()
    {
        lock (_lock)
        {
            _completed = true;
            return ([.. _commands], _unrecorded);
        }
    }
}
