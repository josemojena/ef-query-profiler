using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Text.Json;
using EFQueryProfiler.Storage;

namespace EFQueryProfiler.Analysis;

/// <summary>A run of a statement shape, to open it in its profile.</summary>
internal sealed record QueryLink(string Token, string QueryId);

/// <summary>One statement shape of the session: every query with the same SQL but its values.</summary>
/// <param name="Example">The run the database was asked about: the median by duration.</param>
internal sealed record SessionShape(string Fingerprint, string Sql, int Runs, double TotalMs, ImmutableArray<string> Routes, QueryLink Example);

/// <summary>An index to add, with every statement shape it would serve.</summary>
/// <param name="TotalMs">The time those statements took: what the index acts on, not what it saves.</param>
/// <param name="Covers">Smaller indexes suggested for other shapes, which this one serves too.</param>
internal sealed record IndexPick(
    string Table,
    ImmutableArray<string> Columns,
    string Name,
    string? Code,
    string? Sql,
    ImmutableArray<SessionShape> Shapes,
    int Runs,
    double TotalMs,
    ImmutableArray<string> Routes,
    ImmutableArray<string> Covers);

/// <summary>A rule across the session, with what it said of the shape that took the longest.</summary>
internal sealed record RuleSum(string Rule, Severity Severity, string Message, int Shapes, int Runs, double TotalMs, QueryLink Example);

/// <param name="FullReads">Statement shapes that read every row of it.</param>
internal sealed record TableUse(string Table, int Shapes, int Runs, double TotalMs, int FullReads);

internal sealed record SessionFailure(string Sql, string Message);

internal sealed record EngineVersion(string Engine, string Version);

/// <summary>What the session's stored profiles add up to, each statement shape planned once.</summary>
/// <param name="Skipped">Shapes the database could not plan: a batch of statements, SQL recorded in part, or no connection to ask.</param>
/// <param name="Left">Shapes not asked about: only the ones with the most time are.</param>
/// <param name="Sample">Which run of each shape was planned.</param>
internal sealed record SessionAnalysis(
    int Requests,
    ImmutableDictionary<string, int> Kinds,
    int Shapes,
    int Analyzed,
    int Skipped,
    int Left,
    string Sample,
    ImmutableArray<SessionFailure> Failed,
    ImmutableArray<EngineVersion> Databases,
    ImmutableArray<IndexPick> Indexes,
    ImmutableArray<RuleSum> Rules,
    ImmutableArray<TableUse> Tables,
    ImmutableArray<Finding> Notes);

/// <summary>
/// The analysis of every stored profile at once, a port of the Node query-profiler's session: each
/// statement shape planned once, and the indexes, rules and tables ranked by the time observed in them.
/// </summary>
internal sealed class SessionAnalyzer(QueryExplainer explainer)
{
    /// <summary>The most statement shapes planned in one analysis, by the time they took.</summary>
    public const int MostShapes = 50;

    private const int AtOnce = 4;

    public async Task<SessionAnalysis> AnalyzeAsync(IReadOnlyList<Profile> profiles, CancellationToken cancellationToken)
    {
        var groups = Shapes(profiles);
        var asked = groups.Take(MostShapes).ToList();
        var analyzed = new ConcurrentDictionary<int, QueryAnalysis>();
        var failed = new ConcurrentDictionary<int, SessionFailure>();
        await Parallel.ForEachAsync(
            Enumerable.Range(0, asked.Count),
            new ParallelOptions { MaxDegreeOfParallelism = AtOnce, CancellationToken = cancellationToken },
            async (at, token) =>
            {
                var (analysis, refusal) = await explainer.AnalyzeAsync(asked[at].Sample, measure: false, token);
                if (analysis is { Plan: not null })
                    analyzed[at] = analysis;
                else if (refusal is { Error: "database_error" })
                    failed[at] = new SessionFailure(asked[at].Shape.Sql, refusal.Message ?? refusal.Error);
            });
        var done = analyzed.OrderBy(a => a.Key).Select(a => (asked[a.Key].Shape, Analysis: a.Value)).ToList();

        return new SessionAnalysis(
            profiles.Count,
            profiles.GroupBy(p => JsonNamingPolicy.CamelCase.ConvertName(p.Kind.ToString())).ToImmutableDictionary(g => g.Key, g => g.Count()),
            groups.Count,
            done.Count,
            asked.Count - done.Count - failed.Count,
            groups.Count - asked.Count,
            "median",
            [.. failed.OrderBy(f => f.Key).Select(f => f.Value)],
            [.. done.Select(d => new EngineVersion(d.Analysis.Engine, d.Analysis.Version)).Distinct()],
            Indexes(done),
            Rules(done),
            Tables(done),
            [.. done.SelectMany(d => d.Analysis.Findings).Where(f => f.About == "table").DistinctBy(f => f.Message)]);
    }

    // The shapes by the time they took, each with its median run: the slowest run is often the one
    // with unusual values, and the panel says which run was planned.
    internal static List<(SessionShape Shape, QueryRecord Sample)> Shapes(IReadOnlyList<Profile> profiles) =>
        [
            .. profiles
                .SelectMany(p => p.Queries.Select(q => (Profile: p, Query: q)))
                // Only a database the profiler can ask: PostgreSQL's, in this process.
                .Where(r => r.Query.Database is not null && ExplainStatement.IsStatement(r.Query.Sql))
                .GroupBy(r => (r.Query.Database?.Provider, r.Query.Fingerprint))
                .Select(g =>
                {
                    var runs = g.OrderBy(r => r.Query.DurationMs ?? 0).ToList();
                    var (profile, sample) = runs[runs.Count / 2];
                    var shape = new SessionShape(
                        sample.Fingerprint,
                        sample.Sql,
                        runs.Count,
                        Round(runs.Sum(r => r.Query.DurationMs ?? 0)),
                        [.. runs.Select(r => r.Profile.Request.Url).Distinct()],
                        new QueryLink(profile.Token, sample.Id));
                    return (shape, sample);
                })
                .OrderByDescending(s => s.shape.TotalMs),
        ];

    internal static ImmutableArray<IndexPick> Indexes(List<(SessionShape Shape, QueryAnalysis Analysis)> analyzed)
    {
        var picks = new Dictionary<string, Pick>();
        foreach (var (shape, analysis) in analyzed)
        {
            var seen = new HashSet<string>();
            // A table's note, such as a foreign key with no index, fixes no particular query: it stays a note.
            foreach (var fix in analysis.Findings.Where(f => f.About == "query").Select(f => f.Fix))
            {
                if (fix is not { Index: { } name, On: { } on } || !seen.Add(name))
                    continue;
                var key = on.Table + "\0" + string.Join(",", on.Columns);
                if (!picks.TryGetValue(key, out var pick))
                    picks[key] = pick = new Pick(on, name, fix.Code, fix.Sql);
                pick.Add(shape);
            }
        }
        // An index serves the queries of any index its columns start with: (a) is not needed next to (a, b).
        var kept = new List<Pick>();
        foreach (var pick in picks.Values.OrderByDescending(p => p.On.Columns.Length))
        {
            var wider = kept.FirstOrDefault(other =>
                other.On.Table == pick.On.Table
                && other.On.Columns.Length > pick.On.Columns.Length
                && pick.Names.SequenceEqual(other.Names.Take(pick.Names.Count)));
            if (wider is null)
            {
                kept.Add(pick);
                continue;
            }
            foreach (var shape in pick.Shapes)
                wider.Add(shape);
            wider.Covers.Add(pick.Name);
            wider.Covers.AddRange(pick.Covers);
        }
        return
        [
            .. kept.Select(p => p.ToIndexPick())
                .OrderByDescending(p => p.TotalMs)
                .ThenByDescending(p => p.Runs),
        ];
    }

    internal static ImmutableArray<RuleSum> Rules(List<(SessionShape Shape, QueryAnalysis Analysis)> analyzed)
    {
        var sums = new Dictionary<string, RuleSum>();
        foreach (var (shape, analysis) in analyzed)
            // A finding a hidden value kept from being checked says nothing about the query.
            foreach (var finding in analysis.Findings.Where(f => f.About == "query" && f.Unchecked != true).DistinctBy(f => f.Rule))
                sums[finding.Rule] = sums.TryGetValue(finding.Rule, out var sum)
                    ? sum with
                    {
                        Severity = finding.Severity < sum.Severity ? finding.Severity : sum.Severity,
                        // It says what it found in the shape that took the longest so far.
                        Message = shape.TotalMs > sum.TotalMs / sum.Shapes ? finding.Message : sum.Message,
                        Example = shape.TotalMs > sum.TotalMs / sum.Shapes ? shape.Example : sum.Example,
                        Shapes = sum.Shapes + 1,
                        Runs = sum.Runs + shape.Runs,
                        TotalMs = Round(sum.TotalMs + shape.TotalMs),
                    }
                    : new RuleSum(finding.Rule, finding.Severity, finding.Message, 1, shape.Runs, shape.TotalMs, shape.Example);
        return [.. sums.Values.OrderBy(s => s.Severity).ThenByDescending(s => s.TotalMs)];
    }

    internal static ImmutableArray<TableUse> Tables(List<(SessionShape Shape, QueryAnalysis Analysis)> analyzed)
    {
        var uses = new Dictionary<string, TableUse>();
        foreach (var (shape, analysis) in analyzed)
        {
            var full = analysis.Plan!.Steps.SelectMany(s => s.All())
                .Where(s => s is { Kind: StepKind.Read, Access: Access.Full })
                .Select(s => s.Relation ?? s.Table)
                .ToHashSet();
            foreach (var table in analysis.Tables.Select(t => t.Name).Distinct())
            {
                var use = uses.GetValueOrDefault(table) ?? new TableUse(table, 0, 0, 0, 0);
                uses[table] = use with
                {
                    Shapes = use.Shapes + 1,
                    Runs = use.Runs + shape.Runs,
                    TotalMs = Round(use.TotalMs + shape.TotalMs),
                    FullReads = use.FullReads + (full.Contains(table) ? 1 : 0),
                };
            }
        }
        return [.. uses.Values.OrderByDescending(u => u.TotalMs)];
    }

    private static double Round(double ms) => Math.Round(ms, 2);

    private sealed class Pick(IndexOn on, string name, string? code, string? sql)
    {
        public IndexOn On => on;
        public string Name => name;
        public List<SessionShape> Shapes { get; } = [];
        public List<string> Covers { get; } = [];

        /// <summary>The columns without their direction: a lookup reads an index either way, so (a) begins (a DESC, b).</summary>
        public List<string> Names { get; } = [.. on.Columns.Select(c => c.EndsWith(" DESC", StringComparison.Ordinal) ? c[..^5] : c)];

        public void Add(SessionShape shape)
        {
            if (!Shapes.Contains(shape, ReferenceEqualityComparer.Instance))
                Shapes.Add(shape);
        }

        public IndexPick ToIndexPick()
        {
            var shapes = Shapes.OrderByDescending(s => s.TotalMs).ToImmutableArray();
            return new IndexPick(
                on.Table,
                on.Columns,
                name,
                code,
                sql,
                shapes,
                shapes.Sum(s => s.Runs),
                Round(shapes.Sum(s => s.TotalMs)),
                [.. shapes.SelectMany(s => s.Routes).Distinct()],
                [.. Covers.Distinct()]);
        }
    }
}
