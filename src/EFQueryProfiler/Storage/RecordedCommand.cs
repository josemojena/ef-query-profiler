using Microsoft.EntityFrameworkCore.Diagnostics;

namespace EFQueryProfiler.Storage;

internal enum CommandOutcome
{
    Incomplete,
    Completed,
    Failed,
    Cancelled,
}

internal sealed record CommandError(string Type, string? SqlState);

internal sealed record RecordedCommand(string Sql, DbCommandMethod Method, CommandSource Source, double StartMs)
{
    public CommandOutcome Outcome { get; init; }
    public double? DurationMs { get; init; }
    public double? ReadMs { get; init; }
    public CommandError? Error { get; init; }
}
