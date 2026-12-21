using System.Collections.Immutable;
using EFQueryProfiler.Storage;

namespace EFQueryProfiler.Capture;

internal sealed record RecordedOperation(string? Model, string Action, OriginFrame? Origin)
{
    public OperationRecord ToRecord(string id, ImmutableArray<QueryRecord> queries)
    {
        var startMs = queries.Min(q => q.StartMs);
        // EF Core tells when each command ends, not when the call that ran them returns.
        double? endMs = queries.All(q => q.DurationMs is not null) ? queries.Max(q => q.StartMs + q.DurationMs!.Value + (q.ReadMs ?? 0)) : null;
        return new OperationRecord(
            id,
            Model,
            Action,
            startMs,
            endMs is { } end ? Math.Round(end - startMs, 2) : null,
            queries.Select(q => q.Error).FirstOrDefault(error => error is not null),
            Origin is { } origin ? [origin] : null,
            [.. queries.Select(q => q.Id)]);
    }
}
