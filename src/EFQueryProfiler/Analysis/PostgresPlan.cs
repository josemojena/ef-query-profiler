using System.Collections.Immutable;
using System.Text.Json;

namespace EFQueryProfiler.Analysis;

/// <summary>PostgreSQL's <c>EXPLAIN (FORMAT JSON)</c>, estimated or measured, as steps.</summary>
internal static class PostgresPlan
{
    private static readonly Dictionary<string, Access> Reads = new()
    {
        ["Seq Scan"] = Access.Full,
        ["Index Scan"] = Access.Index,
        ["Index Only Scan"] = Access.IndexOnly,
        ["Bitmap Heap Scan"] = Access.Index,
        ["Tid Scan"] = Access.Unique,
        ["Tid Range Scan"] = Access.Index,
    };

    private static readonly HashSet<string> Joins = ["Nested Loop", "Hash Join", "Merge Join"];
    private static readonly HashSet<string> Sorts = ["Sort", "Incremental Sort"];
    private static readonly HashSet<string> Groups = ["Aggregate", "Group", "Unique", "WindowAgg", "SetOp"];

    public static ImmutableArray<PlanStep> Read(string json)
    {
        using var document = JsonDocument.Parse(json);
        return First(document.RootElement) is { } first && first.TryGetProperty("Plan", out var plan) ? [Step(plan)] : [];
    }

    /// <summary>Where a measured query's time went; nothing for an estimate.</summary>
    public static PlanTiming? Timing(string json)
    {
        using var document = JsonDocument.Parse(json);
        if (First(document.RootElement) is not { } first || Number(first, "Execution Time") is not { } execution)
            return null;
        var jit = first.TryGetProperty("JIT", out var j) && j.TryGetProperty("Timing", out var t) ? Number(t, "Total") : null;
        return new PlanTiming(Number(first, "Planning Time"), execution, jit);
    }

    private static JsonElement? First(JsonElement root) =>
        root.ValueKind == JsonValueKind.Array && root.GetArrayLength() > 0 ? root[0] : null;

    private static PlanStep Step(JsonElement node)
    {
        var type = Text(node, "Node Type") ?? "?";
        ImmutableArray<PlanStep> children = node.TryGetProperty("Plans", out var plans) ? [.. plans.EnumerateArray().Select(Step)] : [];
        var step = new PlanStep(type, StepKind.Other)
        {
            Rows = Number(node, "Plan Rows"),
            Cost = Number(node, "Total Cost"),
            Measured = Measure(node),
            Children = children,
        };
        if (Reads.TryGetValue(type, out var access))
        {
            // A bitmap heap scan finds its rows through the bitmap index scans under it.
            var bitmap = children.SelectMany(child => child.All()).FirstOrDefault(child => child.Index is not null);
            return step with
            {
                Kind = StepKind.Read,
                Table = Text(node, "Alias") ?? Text(node, "Relation Name"),
                Relation = Text(node, "Relation Name"),
                // An index scan without a condition reads every entry, for their order.
                Access = type.StartsWith("Index", StringComparison.Ordinal) && !node.TryGetProperty("Index Cond", out _) ? Access.IndexFull : access,
                Index = Text(node, "Index Name") ?? bitmap?.Index,
                Lookup = Text(node, "Index Cond") ?? bitmap?.Lookup,
                Filter = Text(node, "Filter"),
            };
        }
        if (type == "Bitmap Index Scan")
            return step with { Index = Text(node, "Index Name"), Lookup = Text(node, "Index Cond") };
        if (Joins.Contains(type))
            return step with
            {
                Label = Text(node, "Join Type") is { } join ? $"{type} ({join})" : type,
                Kind = StepKind.Join,
                Lookup = Text(node, "Hash Cond") ?? Text(node, "Merge Cond"),
                Filter = Text(node, "Join Filter"),
            };
        if (Sorts.Contains(type))
            return step with
            {
                Kind = StepKind.Sort,
                Keys = Texts(node, "Sort Key"),
                OnDisk = Text(node, "Sort Space Type") == "Disk" || (Text(node, "Sort Method") ?? "").Contains("external", StringComparison.OrdinalIgnoreCase) ? true : null,
            };
        if (Groups.Contains(type))
            return step with
            {
                Label = Text(node, "Strategy") == "Hashed" ? "HashAggregate" : type,
                Kind = StepKind.Group,
                Keys = Texts(node, "Group Key"),
                OnDisk = Number(node, "HashAgg Batches") > 1 ? true : null,
                Filter = Text(node, "Filter"),
            };
        if (type == "Limit")
            return step with { Kind = StepKind.Limit };
        if (type == "Hash")
        {
            var batches = Number(node, "Hash Batches");
            return step with { Batches = batches, OnDisk = batches > 1 ? true : null };
        }
        if (type == "ModifyTable")
            return step with
            {
                Label = Text(node, "Operation") ?? type,
                Kind = StepKind.Write,
                Table = Text(node, "Alias") ?? Text(node, "Relation Name"),
                Relation = Text(node, "Relation Name"),
            };
        return step with { Table = Text(node, "Alias"), Relation = Text(node, "Relation Name"), Filter = Text(node, "Filter") };
    }

    // PostgreSQL gives rows, time and rows removed per loop; heap fetches are already a total.
    private static MeasuredStep? Measure(JsonElement node)
    {
        if (Number(node, "Actual Loops") is not { } loops)
            return null;
        double? Total(string key) => Number(node, key) is { } value ? Math.Round(value * loops, 2) : null;
        return new MeasuredStep(Total("Actual Rows") ?? 0, loops, Total("Actual Total Time"), Total("Rows Removed by Filter"), Number(node, "Heap Fetches"));
    }

    private static string? Text(JsonElement node, string key) =>
        node.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.String && value.GetString() is { Length: > 0 } text ? text : null;

    private static double? Number(JsonElement node, string key) =>
        node.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Number ? value.GetDouble() : null;

    private static ImmutableArray<string>? Texts(JsonElement node, string key) =>
        node.TryGetProperty(key, out var value) && value.ValueKind == JsonValueKind.Array && value.GetArrayLength() > 0
            ? [.. value.EnumerateArray().Select(item => item.GetString() ?? "")]
            : null;
}
