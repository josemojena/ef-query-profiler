using System.Collections.Immutable;
using System.Data.Common;

namespace EFQueryProfiler.Analysis;

/// <summary>One query with what the database said about it: its plan, its tables in the catalog and its version.</summary>
/// <param name="Prepares">The app's connection prepares statements (Npgsql's Max Auto Prepare), so PostgreSQL may reuse a generic plan.</param>
internal sealed record PlanContext(HintContext Hints, Plan? Plan, ImmutableArray<CatalogTable> Tables, Version Version, bool Prepares = false)
{
    public SqlQuery Sql => Hints.Sql;

    public CatalogTable? Table(string? name) => name is null ? null : Tables.FirstOrDefault(t => t.Name == name);

    /// <summary>Every condition of the statement, WHERE and JOIN, in every block.</summary>
    public ImmutableArray<SqlCondition> Conditions { get; } =
        [.. Hints.Sql.Blocks.SelectMany(b => b.Conditions.Concat(b.Joins.IsDefault ? [] : b.Joins))];

    /// <summary>The query stops at a LIMIT.</summary>
    public bool Limited => Sql.Main.Limit is not null && Hints.Number(Sql.Main.Limit) is null or >= 0;

    public bool Writes => Sql.Kind is SqlQueryKind.Update or SqlQueryKind.Delete;

    /// <summary>Npgsql prepares a statement once it ran it this many times, when Max Auto Prepare is set.</summary>
    public static bool PreparesStatements(string? connectionString)
    {
        if (string.IsNullOrEmpty(connectionString))
            return false;
        var builder = new DbConnectionStringBuilder { ConnectionString = connectionString };
        foreach (var key in new[] { "Max Auto Prepare", "MaxAutoPrepare" })
            if (builder.TryGetValue(key, out var value) && int.TryParse(Convert.ToString(value, System.Globalization.CultureInfo.InvariantCulture), out var most) && most > 0)
                return true;
        return false;
    }
}

/// <summary>A step of the plan that reads a table, with what the catalog and the SQL say about it.</summary>
internal sealed record ReadSubject(int Step, PlanStep Node, CatalogTable? Table, string? Name)
{
    public bool Full => Node.Access == Access.Full;
    public bool IndexFull => Node.Access == Access.IndexFull;
    public bool Measured => Node.Measured is not null;
    public bool Known => Table is not null;
    public bool Small => Rows is < PlanRules.SmallTable;
    public bool Unanalyzed => Table is { Analyzed: false };
    public bool Stale => Table is { Analyzed: true, Modified: { } modified, AnalyzeAfter: { } after } && modified >= after;

    /// <summary>No index serves the read, and one would find fewer rows: <see cref="Advice"/>.</summary>
    public bool Missing => Advice is not null && Misfit is null && Narrowed;

    /// <summary>A condition on the table could let an index find fewer rows, not only give them in order.</summary>
    public bool Narrowed { get; init; }

    /// <summary>An index leads with a column the query looks up, yet the plan reads every row.</summary>
    public bool Served { get; init; }

    /// <summary>Read again for every row on the other side of a nested loop.</summary>
    public bool Inner { get; init; }

    /// <summary>Rows kept or found by a condition: an index read only for its order filters nothing.</summary>
    public bool Filtered { get; init; }

    public bool Limited { get; init; }
    public bool Write { get; init; }
    public bool Broad => Share is >= PlanRules.BroadShare;
    public bool WithoutValues { get; init; }
    public bool Buried => BuriedIn is not null;

    /// <summary>A LIKE with a fixed start on a column that sorts by a language's rules, and no index of it serves LIKE.</summary>
    public bool PatternOpsNeeded => Like is { Leading: null };

    public bool PatternOpsKey => Misfit?.Key.OperatorClass is not null;
    public bool CollationKey => Misfit?.Key.Collation is not null;

    public double? Rows => Table?.Rows ?? Node.Rows;

    /// <summary>The share of the table the plan expects to match, from 0 to 1.</summary>
    public double? Share => Node.Rows is { } rows && Table?.Rows is { } all && all > 0 ? Math.Min(rows / all, 1) : null;

    public ImmutableArray<IndexColumn> Wanted { get; init; } = [];
    public IndexAdvice? Advice { get; init; }
    public (CatalogIndex Index, KeyMisfit Key)? Misfit { get; init; }
    public CatalogIndex? BuriedIn { get; init; }
    public (string Column, string? Type, CatalogIndex? Leading)? Like { get; init; }

    public bool Indexed => Node.Access is Access.Index or Access.IndexOnly or Access.Unique;
    public bool Covering => Node.Access == Access.IndexOnly;
    public bool ManyLoops => Node.Measured is { Loops: >= PlanRules.ManyLoops };

    /// <summary>Rows it read and threw away, over every loop.</summary>
    public double Removed => Node.Measured?.RemovedByFilter ?? 0;

    /// <summary>It threw away far more rows than it kept.</summary>
    public bool Wasteful => Removed >= PlanRules.WastedRows && Removed >= PlanRules.Waste * Math.Max(Node.Measured?.Rows ?? 0, 1);

    /// <summary>Rows it found per loop: estimates are per loop, and what ran is measured over every loop.</summary>
    public double? Actual => Node.Measured is { Loops: > 0 } measured ? measured.Rows / measured.Loops : null;

    /// <summary>A LIMIT, a semi or anti join or a merge join stopped it before it read all it would.</summary>
    public bool StopsEarly { get; init; }

    public bool Misestimated =>
        Actual is { } actual && Node.Rows is { } estimated && !StopsEarly
        && Math.Max(actual / Math.Max(estimated, 1), estimated / Math.Max(actual, 1)) >= PlanRules.Misestimate
        && Math.Max(actual, estimated) >= PlanRules.SmallTable / 10;

    /// <summary>Columns of the table it filters on with =, which no extended statistics tie together.</summary>
    public ImmutableArray<string> Related { get; init; } = [];

    public bool Correlated => Related.Length >= 2;
    public double HeapFetches => Node.Measured?.HeapFetches ?? 0;
    public bool HeapVisits => Covering && HeapFetches >= 1000 && HeapFetches >= 0.1 * (Node.Measured?.Rows ?? 0);

    /// <summary>The batches of the hash it feeds: more than one went to disk.</summary>
    public double? Batches { get; init; }

    public bool HashSpill => Batches > 1;
}

/// <summary>A sort step of the plan, with the index that would give its rows already in order.</summary>
internal sealed record SortSubject(int Step, PlanStep Node, CatalogTable? Table, IndexAdvice? Advice, (CatalogIndex Index, KeyMisfit Key)? Misfit, bool Limited)
{
    public bool Sortable => Advice is not null && Misfit is null;
    public bool PatternOpsKey => Misfit?.Key.OperatorClass is not null;
    public bool CollationKey => Misfit?.Key.Collation is not null;
}

/// <param name="Partial">A partial index whose condition names the column, when the column is compared with a parameter.</param>
/// <param name="Unserved">A LIKE with a fixed start that an index leads with the column for, yet cannot serve.</param>
internal sealed record ConditionSubject(SqlCondition Condition, CatalogTable? Table, CatalogIndex? Partial, (string Column, string? Type, CatalogIndex? Leading)? Unserved);

internal sealed record ForeignKeySubject(CatalogTable Table, CatalogForeignKey Key, bool Indexed);

/// <param name="Other">The index it repeats or begins.</param>
internal sealed record IndexSubject(CatalogTable Table, CatalogIndex Index, bool Redundant, bool Duplicate, CatalogIndex? Other);

/// <summary>Turns a plan, a statement and a catalog into the subjects the rules look at: a port of the Node query-profiler's subjects for PostgreSQL.</summary>
internal static class PlanSubjects
{
    public static IEnumerable<ReadSubject> Reads(PlanContext context)
    {
        if (context.Plan is not { } plan)
            yield break;
        var steps = plan.Steps.SelectMany(s => s.All()).ToList();
        var parents = new Dictionary<PlanStep, PlanStep>(ReferenceEqualityComparer.Instance);
        foreach (var parent in steps)
            foreach (var child in parent.Children)
                parents[child] = parent;
        for (var at = 0; at < steps.Count; at++)
        {
            var step = steps[at];
            if (step.Kind != StepKind.Read)
                continue;
            var name = step.Relation ?? step.Table;
            var table = context.Table(name);
            var inner = InnerSide(step, parents);
            var read = new ReadSubject(at, step, table, name)
            {
                Inner = inner,
                StopsEarly = StopsEarly(step, parents, context, steps),
                Batches = HashBatches(step, parents),
                Limited = context.Limited,
                Write = context.Writes,
                WithoutValues = plan.Generic || plan.Approximate,
                Filtered = step.Filter is not null || step.Lookup is not null
                    || context.Conditions.Any(c => c.Value.Kind != OperandKind.Column && c.Column.Table == name),
            };
            if (table is null)
            {
                yield return read;
                continue;
            }
            var input = new AdviceInput(table, context.Conditions, context.Sql.Main.OrderBy, context.Hints.TextOf, Joins: inner || FilteredElsewhere(context, table.Name));
            var wanted = IndexAdvisor.Wanted(input);
            var advice = IndexAdvisor.Advise(input);
            yield return read with
            {
                Related = Related(context, table),
                Wanted = wanted,
                Advice = advice,
                Served = !wanted.IsEmpty && advice is null,
                Narrowed = IndexAdvisor.Narrows(input),
                Misfit = advice is null ? null : IndexAdvisor.MisfitLookup(input),
                BuriedIn = advice is null ? null : BuriedIndex(table, wanted),
                Like = context.Hints.Sql.Blocks.SelectMany(b => b.Conditions)
                    .Where(c => !c.Alternative && c.Column.Table == table.Name)
                    .Select(c => IndexAdvisor.UnservedPrefix(c, context.Hints.TextOf, table))
                    .FirstOrDefault(u => u is not null),
            };
        }
    }

    public static IEnumerable<SortSubject> Sorts(PlanContext context)
    {
        if (context.Plan is not { } plan)
            yield break;
        var steps = plan.Steps.SelectMany(s => s.All()).ToList();
        var owner = context.Sql.Main.OrderBy.FirstOrDefault()?.Column?.Table;
        var table = context.Table(owner);
        var input = table is null ? null : new AdviceInput(table, context.Conditions, context.Sql.Main.OrderBy, context.Hints.TextOf);
        for (var at = 0; at < steps.Count; at++)
            if (steps[at].Kind == StepKind.Sort)
                yield return new SortSubject(
                    at, steps[at], table,
                    input is null ? null : IndexAdvisor.AdviseSort(input),
                    input is null ? null : IndexAdvisor.MisfitSort(input),
                    context.Limited);
    }

    public static IEnumerable<ConditionSubject> Conditions(PlanContext context) =>
        context.Sql.Blocks.SelectMany(b => b.Conditions).Select(condition =>
        {
            var table = context.Table(condition.Column.Table);
            var valued = condition.Value.Kind is OperandKind.Parameter or OperandKind.Array;
            var partial = valued ? table?.Indexes.FirstOrDefault(i => i.Where is { } where && Mentions(where, condition.Column.Name)) : null;
            var unserved = table is null ? null : IndexAdvisor.UnservedPrefix(condition, context.Hints.TextOf, table);
            return new ConditionSubject(condition, table, partial, unserved);
        });

    public static IEnumerable<ForeignKeySubject> ForeignKeys(PlanContext context) =>
        context.Tables.SelectMany(table => table.ForeignKeys.Select(key => new ForeignKeySubject(table, key, KeyIndexed(table, key))));

    public static IEnumerable<IndexSubject> Indexes(PlanContext context) =>
        context.Tables.SelectMany(table => table.Indexes.Select(index =>
        {
            // Key parts with their direction and operator class: (a) and (a DESC) serve different queries.
            bool Comparable(CatalogIndex other) =>
                !ReferenceEquals(other, index) && other.Valid && !other.Expression && other.Where is null && other.Method == index.Method;
            var plain = index is { Valid: true, Expression: false, Where: null, Unique: false, Primary: false };
            var longer = table.Indexes.FirstOrDefault(other =>
                Comparable(other) && other.Parts.Length > index.Parts.Length && index.Parts.SequenceEqual(other.Parts.Take(index.Parts.Length)));
            var same = table.Indexes.FirstOrDefault(other =>
                Comparable(other) && other.Parts.SequenceEqual(index.Parts) && (other.Primary || other.Unique || string.CompareOrdinal(other.Name, index.Name) < 0));
            return new IndexSubject(table, index, plain && longer is not null, plain && same is not null, same ?? longer);
        }));

    /// <summary>An index finds the rows of a foreign key's columns: a B-tree leading with them, or a hash on its one column.</summary>
    public static bool KeyIndexed(CatalogTable table, CatalogForeignKey key) =>
        table.Indexes.Any(index =>
            index is { Valid: true, Expression: false, Where: null }
            && (index.Method == "btree" || (index.Method == "hash" && index.Columns.Length == 1 && key.Columns.Length == 1))
            && index.Columns.Length >= key.Columns.Length
            && index.Columns.Take(key.Columns.Length).All(key.Columns.Contains));

    // The inner side of a nested loop is read again for every row of the outer side; a hash join, a
    // merge join or a Materialize read it once.
    private static bool InnerSide(PlanStep step, Dictionary<PlanStep, PlanStep> parents)
    {
        var child = step;
        while (parents.TryGetValue(child, out var parent))
        {
            if (parent.Label is "Materialize" or "Hash")
                return false;
            if (parent.Kind == StepKind.Join)
                return parent.Label.StartsWith("Nested Loop", StringComparison.OrdinalIgnoreCase) && parent.Children.IndexOf(child, ReferenceEqualityComparer.Instance) > 0;
            child = parent;
        }
        return false;
    }

    private static bool StopsEarly(PlanStep step, Dictionary<PlanStep, PlanStep> parents, PlanContext context, List<PlanStep> steps)
    {
        if (context.Limited && !steps.Any(s => s.Kind == StepKind.Limit))
            return true;
        var child = step;
        while (parents.TryGetValue(child, out var parent))
        {
            if (parent.Kind == StepKind.Limit || parent.Label.Contains("Semi", StringComparison.OrdinalIgnoreCase) || parent.Label.Contains("Anti", StringComparison.OrdinalIgnoreCase))
                return true;
            if (parent.Label.StartsWith("Merge", StringComparison.OrdinalIgnoreCase) && parent.Kind == StepKind.Join && parent.Children.IndexOf(child, ReferenceEqualityComparer.Instance) > 0)
                return true;
            child = parent;
        }
        return false;
    }

    // The hash a read feeds, before any join: its batches say whether it went to disk.
    private static double? HashBatches(PlanStep step, Dictionary<PlanStep, PlanStep> parents)
    {
        for (var child = step; parents.TryGetValue(child, out var parent); child = parent)
        {
            if (parent.Kind == StepKind.Join)
                return null;
            if (parent.Label == "Hash")
                return parent.Batches;
        }
        return null;
    }

    // Equality filters on several columns of the table, which the planner takes for independent
    // unless extended statistics cover two of them.
    private static ImmutableArray<string> Related(PlanContext context, CatalogTable table)
    {
        var columns = context.Sql.Blocks.SelectMany(b => b.Conditions)
            .Where(c => c is { Kind: ConditionKind.Equality, Alternative: false, Clause: SqlClause.Where } && c.Value.Kind != OperandKind.Column && c.Column.Table == table.Name)
            .Select(c => c.Column.Name)
            .Distinct()
            .ToList();
        var covered = table.Statistics.Any(s => columns.Count(s.Columns.Contains) >= 2);
        return columns.Count >= 2 && !covered ? [.. columns] : [];
    }

    // A filter on another table makes its rows few, and this table is reached through the join.
    private static bool FilteredElsewhere(PlanContext context, string table) =>
        context.Conditions.Any(c =>
            !c.Alternative && c.Value.Kind != OperandKind.Column && c.Column.Table is { } other && other != table
            && c.Kind is ConditionKind.Equality or ConditionKind.Range or ConditionKind.Null);

    /// <summary>An index that has a wanted column, but after another one: it cannot look the column up.</summary>
    private static CatalogIndex? BuriedIndex(CatalogTable table, ImmutableArray<IndexColumn> wanted)
    {
        var names = wanted.Select(c => c.Name).ToHashSet();
        return table.Indexes.FirstOrDefault(index =>
            index.Ordered && !names.Contains(index.Columns[0]) && index.Columns.Skip(1).Any(names.Contains));
    }

    /// <summary>A partial index's condition names the column.</summary>
    private static bool Mentions(string where, string column) =>
        System.Text.RegularExpressions.Regex.IsMatch(where, $"(^|[^\\w])\"?{System.Text.RegularExpressions.Regex.Escape(column)}\"?([^\\w]|$)");
}
