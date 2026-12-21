using System.Globalization;
using System.Text;

namespace EFQueryProfiler.LoadTest;

public static class LoadReport
{
    public static string Markdown(IReadOnlyList<LoadResult> results, LoadSettings settings)
    {
        var text = new StringBuilder();
        text.AppendLine(CultureInfo.InvariantCulture,
            $"{settings.Requests:N0} requests after {settings.Warmup:N0} to warm up, {settings.Concurrency} at a time; the median of {settings.Rounds} rounds. .NET {Environment.Version}, {Environment.ProcessorCount} cores.");
        text.AppendLine();
        text.AppendLine("| Mode  | p50 ms | p95 ms | p99 ms | Requests/s | Allocated KB/request | Heap MB | Working set MB |");
        text.AppendLine("| ----- | -----: | -----: | -----: | ---------: | -------------------: | ------: | -------------: |");
        foreach (var r in results)
            text.AppendLine(CultureInfo.InvariantCulture,
                $"| {r.Mode,-5} | {r.P50Ms,6:F2} | {r.P95Ms,6:F2} | {r.P99Ms,6:F2} | {r.RequestsPerSecond,10:F0} | {r.AllocatedKbPerRequest,20:F1} | {r.HeapMb,7:F1} | {r.WorkingSetMb,14:F0} |");
        return text.ToString();
    }
}
