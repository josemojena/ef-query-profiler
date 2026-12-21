using EFQueryProfiler.Storage;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace EFQueryProfiler.Capture;

internal sealed record RecordedCommand(string Sql, DbCommandMethod Method, CommandSource Source, double StartMs)
{
    public QueryOutcome Outcome { get; init; }
    public double? DurationMs { get; init; }
    public double? ReadMs { get; init; }
    public RecordError? Error { get; init; }

    public QueryRecord ToQueryRecord(string id, int maxSqlLength) => new()
    {
        Id = id,
        Sql = Sql.Length > maxSqlLength ? Sql[..maxSqlLength] + "…" : Sql,
        Fingerprint = SqlShape.Fingerprint(Sql),
        StartMs = Math.Round(StartMs, 2),
        DurationMs = DurationMs is { } duration ? Math.Round(duration, 2) : null,
        ReadMs = ReadMs is { } read ? Math.Round(read, 2) : null,
        Outcome = Outcome,
        Error = Error,
        Method = Method,
        Source = Source,
    };
}
