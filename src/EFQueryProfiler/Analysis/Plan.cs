using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace EFQueryProfiler.Analysis;

/// <summary>
/// How a step reads a table: every row, every entry of an index, some rows through an index, from
/// the index alone, one row by a unique key, or through an index the database built for the query.
/// </summary>
internal enum Access
{
    [JsonStringEnumMemberName("full")] Full,
    [JsonStringEnumMemberName("index-full")] IndexFull,
    [JsonStringEnumMemberName("index")] Index,
    [JsonStringEnumMemberName("index-only")] IndexOnly,
    [JsonStringEnumMemberName("unique")] Unique,
    [JsonStringEnumMemberName("automatic-index")] AutomaticIndex,
}

internal enum StepKind
{
    [JsonStringEnumMemberName("read")] Read,
    [JsonStringEnumMemberName("join")] Join,
    [JsonStringEnumMemberName("sort")] Sort,
    [JsonStringEnumMemberName("group")] Group,
    [JsonStringEnumMemberName("limit")] Limit,
    [JsonStringEnumMemberName("write")] Write,
    [JsonStringEnumMemberName("other")] Other,
}

/// <param name="Rows">Rows it returned, over every loop.</param>
/// <param name="Ms">Time spent in it and under it, over every loop.</param>
/// <param name="RemovedByFilter">Rows it read and threw away, over every loop.</param>
/// <param name="HeapFetches">Rows an index-only read still checked in the table.</param>
internal sealed record MeasuredStep(double Rows, double Loops, double? Ms = null, double? RemovedByFilter = null, double? HeapFetches = null);

/// <summary>One step of a plan, with the database's own words for what it looks up, filters and sorts by.</summary>
internal sealed record PlanStep(string Label, StepKind Kind)
{
    /// <summary>The table as the plan names it: the SQL's alias, when it has one.</summary>
    public string? Table { get; init; }

    /// <summary>The table's real name.</summary>
    public string? Relation { get; init; }

    public Access? Access { get; init; }
    public string? Index { get; init; }
    public string? Lookup { get; init; }
    public string? Filter { get; init; }

    /// <summary>Estimated rows the step returns.</summary>
    public double? Rows { get; init; }

    /// <summary>The planner's cost: a relative unit, not milliseconds.</summary>
    public double? Cost { get; init; }

    public ImmutableArray<string>? Keys { get; init; }
    public bool? OnDisk { get; init; }

    /// <summary>The batches a hash was split into: more than one went to disk.</summary>
    public double? Batches { get; init; }

    public MeasuredStep? Measured { get; init; }
    public ImmutableArray<PlanStep> Children { get; init; } = [];

    /// <summary>This step and every step under it, parents first.</summary>
    public IEnumerable<PlanStep> All() => Children.SelectMany(child => child.All()).Prepend(this);
}

internal sealed record PlanTiming(double? PlanningMs, double? ExecutionMs, double? JitMs);

/// <param name="Generic">Planned without the parameters' values: they were hidden or cut when recorded.</param>
/// <param name="Approximate">Planned with stand-ins for values that were hidden or cut.</param>
/// <param name="Raw">The database's own answer, as it gave it.</param>
internal sealed record Plan(
    string Engine,
    string Version,
    bool Measured,
    bool Generic,
    bool Approximate,
    PlanTiming? Timing,
    ImmutableArray<PlanStep> Steps,
    string Raw);
