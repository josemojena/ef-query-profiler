using System.Collections.Immutable;
using System.Globalization;
using static EFQueryProfiler.Analysis.Severity;

namespace EFQueryProfiler.Analysis;

/// <summary>What a plan rule found, before the analyzer adds the rule's id, severity and docs.</summary>
/// <param name="About">"query", or "table" for a key or an index of a table the query reads, whatever the query.</param>
/// <param name="Step">The plan step it is about, by its place among every step, parents first.</param>
internal sealed record PlanHint(string Message, string About = "query", string? Table = null, string? Column = null, int? Step = null, HintFix? Fix = null);

/// <summary>A rule that needs the database: its plan, its catalog or its version.</summary>
internal sealed record PlanRule(string Id, string Applies, Severity Severity, string? Docs, Func<PlanContext, IEnumerable<PlanHint>> Check);

/// <summary>
/// The rules that ask the database, ported from the Node query-profiler: what the plan does, and
/// what the catalog says about the tables, their indexes, statistics, collations and keys.
/// </summary>
internal static class PlanRules
{
    /// <summary>Fewer rows than this, and reading them all is often what the database should do.</summary>
    public const double SmallTable = 1000;

    /// <summary>A filter that keeps a fifth of a table or more: an index finds those rows no cheaper.</summary>
    public const double BroadShare = 0.2;

    private const string Manual = "https://www.postgresql.org/docs/current/";

    public static readonly ImmutableArray<PlanRule> All =
    [
        Read("full-scan-missing-index", "*", Problem, null,
            r => r.Full && r.Missing && !r.Buried && !r.Small && !r.Inner && !r.Write && !r.Broad,
            r => $"Reads every row of {Q(r.Name)} to find the ones it wants: no index has {Columns(r)}.", IndexFix),
        Read("full-scan-small-table", "*", Info, null,
            r => r.Full && r.Missing && !r.Buried && r.Small && !r.Inner && !r.Broad,
            r => $"Reads all {N(r.Rows)} rows of {Q(r.Name)}: cheap at this size, but no index has {Columns(r)}, so it will read every row as the table grows.", IndexFix),
        Read("full-scan-index-skipped", "postgres", Warning, "indexes-examine.html",
            r => r.Full && r.Served && !r.Broad && !r.Small && !r.Measured && !r.Unanalyzed && !r.Stale,
            r => $"Reads every row of {Q(r.Name)} although an index leads with {Columns(r)}: the database expects many rows to match, or the condition does not match how the index is built (a cast, a collation, an operator class).", Analyze),
        Read("full-scan-index-skipped-small", "postgres", Info, "indexes-examine.html",
            // Unlike the Node rule, not when most rows match: such a read never moves to the index.
            r => r.Full && r.Served && r.Small && !r.Broad,
            r => $"Reads all {N(r.Rows)} rows of {Q(r.Name)} instead of its index on {Columns(r)}: with this few rows that is cheaper, and it will switch to the index as the table grows."),
        Read("join-without-index", "*", Problem, null,
            r => r.Inner && (r.Full || r.IndexFull) && r.Missing && !r.Buried,
            r => $"Reads {Q(r.Name)} again for every row it is joined with: no index has {Columns(r)}.", IndexFix),
        Read("write-scan", "*", Problem, null,
            r => r.Write && r.Full && r.Missing && !r.Small && !r.Broad,
            r => $"Reads every row of {Q(r.Name)} to find the rows to change: no index has {Columns(r)}.", IndexFix),
        Read("full-index-scan", "*", Warning, null,
            r => r.IndexFull && !r.Inner && r.Filtered && !r.Small && !r.Limited,
            r => $"Reads every entry of the index {Q(r.Node.Index)} on {Q(r.Name)}: none starts with the columns it filters on, {Columns(r)}.", IndexFix),
        new("sort-without-index", "*", Warning, null, c => PlanSubjects.Sorts(c)
            .Where(s => s.Sortable && s.Limited)
            .Select(s => new PlanHint(
                $"Sorts every matching row to return the first ones: an index on {Names(s.Advice!.Columns)} gives them in order and stops at the limit.",
                Table: s.Table?.Name, Step: s.Step, Fix: IndexFix(s.Advice, c)))),
        Index("redundant-index", "*", Info, null,
            i => i.Redundant,
            i => $"The index {Q(i.Index.Name)} on {Q(i.Table.Name)} is the start of {Q(i.Other!.Name)}, which serves the same queries a little slower: one index fewer to update on every write.", DropIndex),
        Index("duplicate-index", "*", Warning, null,
            i => i.Duplicate,
            i => $"The indexes {Q(i.Index.Name)} and {Q(i.Other!.Name)} on {Q(i.Table.Name)} have the same columns, order and operator classes: every write updates both.", DropIndex),
        Read("full-scan-broad-filter", "*", Info, null,
            r => r.Full && r.Served && r.Broad && !r.Small,
            r => $"Reads every row of {Q(r.Name)}: about {Math.Round(r.Share!.Value * 100)}% of them match, so its index on {Columns(r)} would not save reads."),
        Read("never-analyzed", "postgres", Info, "indexes-examine.html",
            r => r.Unanalyzed && r.Known,
            r => $"{Q(r.Name)} has no statistics yet, so the plan guesses how many rows match, and every choice it makes about indexes is a guess too.", Analyze),
        Read("full-scan-unanalyzed", "postgres", Warning, "indexes-examine.html",
            r => r.Full && r.Served && r.Unanalyzed && !r.Small,
            r => $"Reads every row of {Q(r.Name)} although an index leads with {Columns(r)}: {Q(r.Name)} has no statistics, so the plan cannot tell how few rows match.", Analyze),
        Read("stale-statistics-scan", "postgres", Warning, "routine-vacuuming.html#VACUUM-FOR-STATISTICS",
            r => r.Full && r.Served && r.Stale && !r.Measured && !r.Small,
            r => $"Reads every row of {Q(r.Name)} although an index leads with {Columns(r)}: {N(r.Table!.Modified)} rows changed since its last ANALYZE, so the plan counts with old numbers.", Analyze),
        Read("buried-column", "postgres@<18", Warning, "indexes-multicolumn.html",
            r => r.Full && r.Buried && !r.Small && !r.Inner && !r.Write,
            r => $"Reads every row of {Q(r.Name)}: the index {Q(r.BuriedIn!.Name)} has {Columns(r)}, but after {Q(r.BuriedIn.Columns[0])}, and PostgreSQL searches an index from its first column.", IndexFix),
        Read("buried-column", "postgres@18", Warning, "indexes-multicolumn.html",
            r => r.Full && r.Buried && !r.Small && !r.Inner && !r.Write,
            r => $"Reads every row of {Q(r.Name)}: the index {Q(r.BuriedIn!.Name)} has {Columns(r)} after {Q(r.BuriedIn.Columns[0])}, and PostgreSQL 18 skips through such an index only when {Q(r.BuriedIn.Columns[0])} has few distinct values.", IndexFix),
        Read("buried-join", "postgres", Problem, "planner-optimizer.html#PLANNER-OPTIMIZER-GENERATING-POSSIBLE-PLANS",
            r => r.Inner && (r.Full || r.IndexFull) && r.Buried,
            r => $"Reads {Q(r.Name)} again for every joined row: the index {Q(r.BuriedIn!.Name)} has {Columns(r)}, but after {Q(r.BuriedIn.Columns[0])}, so it cannot look them up.", IndexFix),
        Read("planned-without-values", "postgres", Info, "sql-prepare.html",
            r => r.WithoutValues && r.Full && r.Served && !r.Small,
            r => $"Planned without the parameters' real values, so this full read of {Q(r.Name)} may not be the plan the app gets: the values decide whether the index on {Columns(r)} pays."),
        new("prefix-needs-pattern-ops", "postgres", Warning, Manual + "indexes-opclass.html", c => PlanSubjects.Conditions(c)
            .Where(s => s.Unserved is { Leading: not null })
            .Select(s => new PlanHint(
                $"LIKE with a fixed start on {Q(s.Condition.Column.Name)} could read a range of {Q(s.Unserved!.Value.Leading!.Name)}, but the column sorts by a language's rules: only an index with text_pattern_ops, or the C collation, serves LIKE.",
                Table: s.Table?.Name, Column: s.Condition.Column.Name, Fix: PatternOps(s.Table!, s.Unserved.Value.Column, s.Unserved.Value.Type, c)))),
        Read("full-scan-needs-pattern-ops", "postgres", Warning, "indexes-opclass.html",
            r => r.PatternOpsNeeded && (r.Full || r.IndexFull) && !r.Small,
            r => $"Reads every row of {Q(r.Name)} for a LIKE with a fixed start on {Q(r.Like!.Value.Column)}: the column sorts by a language's rules, so only an index with {IndexAdvisor.PatternClass(r.Like.Value.Type)}, or the C collation, serves LIKE.",
            (r, c) => PatternOps(r.Table!, r.Like!.Value.Column, r.Like.Value.Type, c)),
        Read("full-scan-pattern-ops-index", "postgres", Warning, "indexes-opclass.html",
            r => r.PatternOpsKey && r.Full && !r.Small,
            r => $"Reads every row of {Q(r.Name)} although {Q(r.Misfit!.Value.Index.Name)} leads with {Q(r.Misfit.Value.Key.Column)}: its operator class, {r.Misfit.Value.Key.OperatorClass}, serves = and LIKE but not <, <=, >, >= or ORDER BY, which need an index with the default operator class as well.", IndexFix),
        Read("full-scan-collation-index", "postgres", Warning, "indexes-collations.html",
            r => r.CollationKey && r.Full && !r.Small,
            r => $"Reads every row of {Q(r.Name)} although {Q(r.Misfit!.Value.Index.Name)} leads with {Q(r.Misfit.Value.Key.Column)}: the index holds it in the collation {Q(r.Misfit.Value.Key.Collation)}, and the query compares it in the column's, {Q(r.Misfit.Value.Key.ColumnCollation)}. An index serves =, <, > and ORDER BY only in the collation the query compares in.", IndexFix),
        new("sort-pattern-ops-index", "postgres", Warning, Manual + "indexes-opclass.html", c => PlanSubjects.Sorts(c)
            .Where(s => s.PatternOpsKey && s.Limited)
            .Select(s => new PlanHint(
                $"Sorts every matching row to return the first ones: {Q(s.Misfit!.Value.Index.Name)} holds {Q(s.Misfit.Value.Key.Column)} with {s.Misfit.Value.Key.OperatorClass}, which has no <, the operator ORDER BY sorts with, so the index cannot give the rows in order. An index with the default operator class gives them in order and stops at the limit.",
                Table: s.Table?.Name, Step: s.Step, Fix: IndexFix(s.Advice, c)))),
        new("sort-collation-index", "postgres", Warning, Manual + "indexes-collations.html", c => PlanSubjects.Sorts(c)
            .Where(s => s.CollationKey && s.Limited)
            .Select(s => new PlanHint(
                $"Sorts every matching row to return the first ones: {Q(s.Misfit!.Value.Index.Name)} holds {Q(s.Misfit.Value.Key.Column)} in the collation {Q(s.Misfit.Value.Key.Collation)}, not the column's {Q(s.Misfit.Value.Key.ColumnCollation)}, so it cannot give the rows in the column's order. An index in the column's collation gives them in order and stops at the limit.",
                Table: s.Table?.Name, Step: s.Step, Fix: IndexFix(s.Advice, c)))),
        new("partial-index-parameter", "postgres", Warning, Manual + "indexes-partial.html", c => PlanSubjects.Conditions(c)
            .Where(s => s.Partial is not null && c.Prepares)
            .Select(s => new PlanHint(
                $"{Q(s.Condition.Column.Name)} is compared with a parameter, and the partial index {Q(s.Partial!.Name)} (WHERE {s.Partial.Where}) applies only when the planner sees the value: the connection prepares statements (Max Auto Prepare), and a reused generic plan cannot use it.",
                Table: s.Table?.Name, Column: s.Condition.Column.Name,
                Fix: new HintFix("custom-plan", "Plan with the values every time, for this connection or the app's role, so the partial index applies; or give the index a condition with no parameter.", Sql: "SET plan_cache_mode = force_custom_plan;")))),
        new("count-every-row", "postgres", Info, Manual + "functions-aggregate.html", CountEveryRow),
        new("foreign-key-without-index", "postgres", Warning, Manual + "ddl-constraints.html#DDL-CONSTRAINTS-FK", c => PlanSubjects.ForeignKeys(c)
            .Where(k => !k.Indexed)
            .Select(k => new PlanHint(
                $"{Q(k.Table.Name)}.{Names(k.Key.Columns.Select(n => new IndexColumn(n)))} references {Q(k.Key.References.Table)} with no index: PostgreSQL does not create one, so a join on it, or a delete in {Q(k.Key.References.Table)}, reads all of {Q(k.Table.Name)}.",
                "table", k.Table.Name, Fix: IndexFix(IndexAdvisor.Write(k.Table, k.Key.Columns.Select(n => new IndexColumn(n))), c)))),
        Index("invalid-index", "postgres", Problem, Manual + "sql-createindex.html#SQL-CREATEINDEX-CONCURRENTLY",
            i => !i.Index.Valid,
            i => $"The index {Q(i.Index.Name)} on {Q(i.Table.Name)} is invalid: queries ignore it, but every write still updates it.",
            i => new HintFix("rebuild-index", "Build it again, outside any transaction: REINDEX … CONCURRENTLY does not block writes while it runs.",
                Sql: $"REINDEX INDEX CONCURRENTLY {Q(i.Table.Schema)}.{Q(i.Index.Name)};")),
    ];

    /// <summary>What the rules find in a query the database was asked about.</summary>
    public static ImmutableArray<Finding> Findings(PlanContext context, IEnumerable<PlanRule>? rules = null)
    {
        var findings = new List<Finding>();
        foreach (var rule in rules ?? All)
        {
            if (!Applies(rule.Applies, context.Version))
                continue;
            List<PlanHint> hints;
            // A rule that trips over a plan or catalog it does not expect says nothing, and the rest still run.
            try
            {
                hints = [.. rule.Check(context)];
            }
            catch (Exception)
            {
                continue;
            }
            foreach (var hint in hints)
                if (!findings.Any(f => f.Rule == rule.Id && f.Message == hint.Message))
                    findings.Add(new Finding(rule.Id, rule.Severity, hint.About, hint.Message, hint.Table, hint.Column, hint.Fix, rule.Docs, Step: hint.Step));
        }
        return [.. findings.OrderBy(f => f.Severity)];
    }

    /// <summary>"*", "postgres", or a version: "postgres@18" from 18 on, "postgres@&lt;18" before it.</summary>
    public static bool Applies(string applies, Version version) => applies switch
    {
        "*" or "postgres" => true,
        _ when applies.StartsWith("postgres@<", StringComparison.Ordinal) => version.Major < int.Parse(applies[10..], CultureInfo.InvariantCulture),
        _ when applies.StartsWith("postgres@", StringComparison.Ordinal) => version.Major >= int.Parse(applies[9..], CultureInfo.InvariantCulture),
        _ => false,
    };

    private static PlanRule Read(string id, string applies, Severity severity, string? docs, Func<ReadSubject, bool> when, Func<ReadSubject, string> message, Func<ReadSubject, PlanContext, HintFix?>? fix = null) =>
        new(id, applies, severity, docs is null ? null : Manual + docs, c => PlanSubjects.Reads(c)
            .Where(when)
            .Select(r => new PlanHint(message(r), Table: r.Table?.Name ?? r.Name, Step: r.Step, Fix: fix?.Invoke(r, c))));

    private static PlanRule Index(string id, string applies, Severity severity, string? docs, Func<IndexSubject, bool> when, Func<IndexSubject, string> message, Func<IndexSubject, HintFix?> fix) =>
        new(id, applies, severity, docs, c => PlanSubjects.Indexes(c)
            .Where(when)
            .Select(i => new PlanHint(message(i), "table", i.Table.Name, Fix: fix(i))));

    private static IEnumerable<PlanHint> CountEveryRow(PlanContext c)
    {
        var tables = c.Sql.Blocks.SelectMany(b => b.Tables).Distinct().ToList();
        if (!c.Sql.Main.CountOnly || c.Sql.Blocks.Any(b => !b.Conditions.IsEmpty || b.Filtered) || tables.Count != 1)
            yield break;
        if (c.Table(tables[0]) is { Rows: >= SmallTable } table)
            yield return new PlanHint(
                $"Counts all {N(table.Rows)} rows of {Q(table.Name)}: PostgreSQL reads the whole table, or a whole index, on every call.",
                Table: table.Name);
    }

    private static HintFix? IndexFix(ReadSubject read, PlanContext context) => IndexFix(read.Advice, context);

    /// <summary>The index in SQL, and as HasIndex when the model maps its table and columns without doubt.</summary>
    private static HintFix? IndexFix(IndexAdvice? advice, PlanContext context)
    {
        if (advice is null)
            return null;
        return EfIndex.For(context.Hints.Query.Model, advice.Schema, advice.Table, advice.Columns, advice.Name) switch
        {
            { Declared: { } declared } => new HintFix(
                "index",
                $"The model already declares {Q(declared)} on {Names(advice.Columns)}, and the database does not have it: a migration is pending. Apply it with dotnet ef database update."),
            { Code: { } code } ef => new HintFix("index", $"Add an index on {Names(advice.Columns)} to the {ef.Entity} entity, then add a migration.", code, advice.Sql),
            _ => new HintFix("index", $"Add an index on {Names(advice.Columns)} of {Q(advice.Table)}.", Sql: advice.Sql),
        };
    }

    private static HintFix? Analyze(ReadSubject read, PlanContext context) =>
        read.Table is not { } table ? null
        : new HintFix("analyze", "Gather fresh statistics on the table, so the plan counts rows right.", Sql: $"ANALYZE {Q(table.Schema)}.{Q(table.Name)};");

    private static HintFix? DropIndex(IndexSubject subject) =>
        subject.Index.Unique || subject.Index.Primary ? null
        : new HintFix("drop-index", "Remove it, and its HasIndex in the model if it has one.", Sql: $"DROP INDEX {Q(subject.Table.Schema)}.{Q(subject.Index.Name)};");

    private static HintFix PatternOps(CatalogTable table, string column, string? type, PlanContext context)
    {
        var operatorClass = IndexAdvisor.PatternClass(type);
        var name = $"IX_{table.Name}_{column}_pattern";
        return new HintFix(
            "pattern-ops",
            $"An index with {operatorClass} serves LIKE with a fixed start and =, but not <, > or ORDER BY, which need a plain index.",
            EfIndex.For(context.Hints.Query.Model, table.Schema, table.Name, [new IndexColumn(column)], name, operatorClass)?.Code,
            $"CREATE INDEX {Q(name)} ON {Q(table.Schema)}.{Q(table.Name)} ({Q(column)} {operatorClass});");
    }

    private static string Columns(ReadSubject read) => Names(read.Advice?.Columns ?? read.Wanted);

    private static string Names(IEnumerable<IndexColumn> columns) => string.Join(", ", columns.Select(c => Q(c.Name)));

    private static string Q(string? name) => $"\"{name}\"";

    private static string N(double? number) => (number ?? 0).ToString("#,##0.##", CultureInfo.InvariantCulture);
}
