using System.Collections.Immutable;
using EFQueryProfiler.Storage;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace EFQueryProfiler.Analysis;

internal static class ProfileAnalyzer
{
    public static ImmutableArray<Warning> Analyze(Profile profile, QueryProfilerOptions options)
    {
        // A failed attempt is left out, so the retry that follows is not taken for a repeat. So is
        // what Migrate() runs: it reads the history again once it holds the lock, which the app cannot change.
        var completed = profile.Queries
            .Where(q => q.Outcome == QueryOutcome.Completed && q.Source != CommandSource.Migrations && !SqlShape.IsTransactionControl(q.Sql))
            .ToList();
        var warnings = ImmutableArray.CreateBuilder<Warning>();

        foreach (var shape in completed.Where(q => q.Fingerprint != "").GroupBy(q => q.Fingerprint))
            if (Runs(shape) >= options.NPlusOneThreshold && !AllIdentical(shape))
                warnings.Add(new Warning(WarningKind.NPlusOne, Ids(shape), shape.Key));

        foreach (var same in completed.Where(q => q.DuplicateKey is not null).GroupBy(q => q.DuplicateKey))
            if (Runs(same) > 1)
                warnings.Add(new Warning(WarningKind.Duplicate, Ids(same), same.First().Fingerprint));

        foreach (var query in profile.Queries.Where(q => q.DurationMs >= options.SlowQueryMs))
            warnings.Add(new Warning(WarningKind.Slow, [query.Id], query.Fingerprint));

        if (profile.Summary.UnrecordedQueries > 0)
            warnings.Add(new Warning(WarningKind.Truncated, []));

        return warnings.ToImmutable();
    }

    /// <summary>How many times the app asked for these queries: one SaveChanges may send a statement for each row.</summary>
    public static int Runs(IEnumerable<QueryRecord> queries) =>
        queries.Select(q => q.Source == CommandSource.SaveChanges ? q.OpId ?? q.Id : q.Id).Distinct().Count();

    // The same statement with the same values every time is a repeat to remove, not a loop to rewrite.
    private static bool AllIdentical(IEnumerable<QueryRecord> queries) =>
        queries.Select(q => q.DuplicateKey).Distinct().ToList() is [not null];

    private static ImmutableArray<string> Ids(IEnumerable<QueryRecord> queries) => [.. queries.Select(q => q.Id)];
}
