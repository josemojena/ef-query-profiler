using System.Collections.Immutable;
using System.Text.RegularExpressions;

namespace EFQueryProfiler.Analysis;

/// <summary>
/// What trying a suggested index showed: the plan without it and with it, created in a transaction
/// that was rolled back, and what keeping it would cost. The panel downloads it as the comparison.
/// </summary>
/// <param name="Index">The index as the fix names it.</param>
/// <param name="Query">The query as the profile recorded it.</param>
/// <param name="Sql">The CREATE INDEX the fix gives, run under another name.</param>
/// <param name="Used">The planner chose the index once it existed.</param>
/// <param name="Serves">When it did not, on a small table: told to avoid reading every row, it used the index to find them.</param>
/// <param name="Inconclusive">Why the trial cannot tell whether the database would use it, when it cannot.</param>
/// <param name="Before">The plan's estimated cost without the index.</param>
/// <param name="After">The plan's estimated cost with it.</param>
/// <param name="Plan">The plan with the index, under the fix's name.</param>
/// <param name="Runs">Execution times on each side, when measuring is on.</param>
/// <param name="Unmeasured">Why the two sides were not run, when they were not.</param>
/// <param name="Table">The table the index is on, from the catalog.</param>
/// <param name="Recounted">The row count building the index wrote to pg_class, which the rollback kept, when it changed.</param>
internal sealed record IndexTrial(
    string Index,
    string Query,
    string Sql,
    bool Used,
    bool? Serves,
    string? Inconclusive,
    double? Before,
    double? After,
    Plan PlanBefore,
    Plan Plan,
    TrialRuns? Runs,
    string? Unmeasured,
    IndexUpkeep Upkeep,
    CatalogTable? Table,
    Recount? Recounted);

/// <param name="Before">Null when PostgreSQL had never counted the table.</param>
internal sealed record Recount(double? Before, double? After);

internal sealed record TableCount(double? Rows, long Pages);

/// <summary>Execution times in milliseconds, after a run that warmed the cache, without the index and with it.</summary>
internal sealed record TrialRuns(ImmutableArray<double> Before, ImmutableArray<double> After)
{
    public double? BeforeMs => Median(Before);
    public double? AfterMs => Median(After);

    private static double? Median(ImmutableArray<double> times) =>
        times.IsEmpty ? null : times.Order().ElementAt(times.Length / 2);
}

/// <summary>What keeping the index costs: its size, and the writes that would update it.</summary>
/// <param name="IndexBytes">The size PostgreSQL built it at.</param>
/// <param name="Writes">Rows inserted, updated and deleted in the table since its statistics were last reset.</param>
internal sealed record IndexUpkeep(long IndexBytes, double? Writes, double? Rows, double? TableBytes);

internal static partial class IndexTrials
{
    public const string MeasuringOff = "Measuring is off, so the two sides are compared by the planner's estimated cost: MeasurePlans runs each a few times.";

    public const string UnusableInTrial =
        "PostgreSQL does not use an index in the transaction that builds it while another transaction can still see older versions of some rows of the table, so this trial cannot tell. Try it again once those transactions end, or create the index in a migration.";

    public static string NewName() => $"ef_query_profiler_trial_{Guid.NewGuid():N}"[..40];

    /// <summary>The fix's CREATE INDEX under another name; null when it is not one plain CREATE INDEX.</summary>
    public static string? Rename(string sql, string name)
    {
        var match = CreateIndex().Match(sql.Trim());
        return match.Success ? $"CREATE INDEX \"{name}\" ON {match.Groups["rest"].Value}" : null;
    }

    public static bool Uses(Plan plan, string index) =>
        plan.Steps.SelectMany(s => s.All()).Any(s => s.Index == index);

    // Told to avoid full reads, a planner may read a whole index instead: that serves only an order.
    public static bool Serves(Plan plan, string index)
    {
        var steps = plan.Steps.SelectMany(s => s.All()).ToList();
        return steps.Any(s => s.Index == index && (s.Lookup is not null || !steps.Any(other => other.Kind == StepKind.Sort)));
    }

    public static Plan Renamed(Plan plan, string from, string to) =>
        plan with
        {
            Steps = [.. plan.Steps.Select(s => Renamed(s, from, to))],
            Raw = plan.Raw.Replace(from, to, StringComparison.Ordinal),
        };

    private static PlanStep Renamed(PlanStep step, string from, string to) =>
        step with
        {
            Index = step.Index == from ? to : step.Index,
            Children = [.. step.Children.Select(c => Renamed(c, from, to))],
        };

    [GeneratedRegex("""^CREATE INDEX "(?:[^"]|"")+" ON (?<rest>[^;]+;?)$""")]
    private static partial Regex CreateIndex();
}
