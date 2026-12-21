namespace EFQueryProfiler.Storage;

internal static class QueryTime
{
    public static double Busy(IEnumerable<QueryRecord> queries)
    {
        var (total, busyUntil) = (0.0, 0.0);
        foreach (var query in queries.OrderBy(q => q.StartMs))
        {
            var end = query.StartMs + (query.DurationMs ?? 0);
            total += Math.Max(0, end - Math.Max(query.StartMs, busyUntil));
            busyUntil = Math.Max(busyUntil, end);
        }
        return total;
    }
}
