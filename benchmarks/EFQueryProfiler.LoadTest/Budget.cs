using System.Globalization;
using System.Text.Json;

namespace EFQueryProfiler.LoadTest;

/// <summary>How much each mode may cost over <see cref="LoadMode.Off"/>, from budget.json.</summary>
public static class Budget
{
    public static List<string> Check(IReadOnlyList<LoadResult> results, string file)
    {
        var budget = JsonSerializer.Deserialize(File.ReadAllText(file), LoadJson.Default.DictionaryStringDictionaryStringDouble)!;
        var off = results.Single(r => r.Mode == LoadMode.Off);
        var broken = new List<string>();
        foreach (var result in results.Where(r => r.Mode != LoadMode.Off))
        {
            if (!budget.TryGetValue(result.Mode.ToString(), out var limits))
                continue;
            Over("p50 ms", result.P50Ms - off.P50Ms);
            Over("p95 ms", result.P95Ms - off.P95Ms);
            Over("allocated KB/request", result.AllocatedKbPerRequest - off.AllocatedKbPerRequest);
            Over("heap MB", result.HeapMb - off.HeapMb);

            void Over(string name, double extra)
            {
                if (limits.TryGetValue(name, out var limit) && extra > limit)
                    broken.Add(string.Create(CultureInfo.InvariantCulture, $"{result.Mode} adds {extra:F2} {name}, the budget is {limit:F2}"));
            }
        }
        return broken;
    }
}
