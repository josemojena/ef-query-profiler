using System.Text.Json.Serialization;

namespace EFQueryProfiler.LoadTest;

/// <param name="AllocatedKbPerRequest">Everything the process allocated, the client included: the same in every mode, so differences are the profiler's.</param>
/// <param name="HeapMb">The managed heap after a full collection, with the history the run left.</param>
public sealed record LoadResult(
    LoadMode Mode,
    int Requests,
    double P50Ms,
    double P95Ms,
    double P99Ms,
    double RequestsPerSecond,
    double AllocatedKbPerRequest,
    double HeapMb,
    double WorkingSetMb)
{
    public static LoadResult Median(IEnumerable<LoadResult> rounds)
    {
        var all = rounds.ToList();
        double Of(Func<LoadResult, double> figure) => all.Select(figure).Order().ElementAt(all.Count / 2);
        return new LoadResult(
            all[0].Mode, all[0].Requests, Of(r => r.P50Ms), Of(r => r.P95Ms), Of(r => r.P99Ms), Of(r => r.RequestsPerSecond),
            Of(r => r.AllocatedKbPerRequest), Of(r => r.HeapMb), Of(r => r.WorkingSetMb));
    }
}

[JsonSourceGenerationOptions(UseStringEnumConverter = true, WriteIndented = false)]
[JsonSerializable(typeof(LoadResult))]
[JsonSerializable(typeof(Dictionary<string, Dictionary<string, double>>))]
internal sealed partial class LoadJson : JsonSerializerContext;
