using System.Security.Cryptography;
using EFQueryProfiler.Storage;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Routing;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace EFQueryProfiler.Capture;

internal sealed class ProfileRecorder(string method, TimeProvider time)
{
    private readonly long _startTimestamp = time.GetTimestamp();
    private readonly Lock _lock = new();
    private readonly List<RecordedCommand> _commands = [];
    private readonly Dictionary<Guid, int> _indexById = [];
    private bool _completed;

    public string Token { get; } = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(3));
    public DateTimeOffset StartedAt { get; } = time.GetUtcNow();

    private double ElapsedMs => time.GetElapsedTime(_startTimestamp).TotalMilliseconds;

    public void BeginCommand(Guid id, string sql, DbCommandMethod commandMethod, CommandSource source)
    {
        var command = new RecordedCommand(sql, commandMethod, source, ElapsedMs);
        lock (_lock)
        {
            if (_completed)
                return;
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

    public RequestProfile Complete(HttpContext context, ProfileOutcome outcome)
    {
        var endpoint = context.GetEndpoint();
        var route = (endpoint as RouteEndpoint)?.RoutePattern.RawText;
        var action = endpoint?.Metadata.GetMetadata<ControllerActionDescriptor>();

        return new RequestProfile(
            Token,
            method,
            route is null ? null : "/" + route.TrimStart('/'),
            action is null ? null : $"{action.ControllerTypeInfo.Name}.{action.ActionName}",
            outcome == ProfileOutcome.Completed ? context.Response.StatusCode : null,
            outcome,
            StartedAt,
            ElapsedMs,
            CloseCommands());
    }

    private RecordedCommand[] CloseCommands()
    {
        lock (_lock)
        {
            _completed = true;
            return [.. _commands];
        }
    }
}
