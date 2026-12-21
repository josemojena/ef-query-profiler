using System.Collections.Immutable;

namespace EFQueryProfiler.Analysis;

internal sealed record IndexColumn(string Name, bool Descending = false);

/// <summary>An index to add: its columns in order, a name, and the SQL that creates it.</summary>
internal sealed record IndexAdvice(string Schema, string Table, ImmutableArray<IndexColumn> Columns, string Name, string Sql);

/// <summary>How an index key holds its column otherwise than the query compares it.</summary>
/// <param name="OperatorClass">A *_pattern_ops class: it serves = and LIKE, not &lt;, &gt; or ORDER BY.</param>
/// <param name="Collation">A collation other than the column's: the key serves no =, range or ORDER BY in the column's.</param>
internal sealed record KeyMisfit(string Column, string? OperatorClass = null, string? Collation = null, string? ColumnCollation = null);

/// <summary>What the advisor looks at for one table of a query.</summary>
/// <param name="Conditions">Every condition of the query, on any table, WHERE and JOIN: the ones on this table are picked out.</param>
/// <param name="Text">A LIKE pattern's text, when the SQL or the recorded values show it.</param>
/// <param name="Joins">Count a join's columns too: when another table is filtered, or this one is read again for each joined row, its rows are found through the join.</param>
internal sealed record AdviceInput(
    CatalogTable Table,
    ImmutableArray<SqlCondition> Conditions,
    ImmutableArray<SqlOrderKey> OrderBy,
    Func<SqlOperand, string?> Text,
    bool Joins = true)
{
    /// <summary>The indexes that keep their rows in key order: valid, plain B-trees.</summary>
    public IEnumerable<CatalogIndex> Ordered => Table.Indexes.Where(i => i.Ordered);
}

/// <summary>
/// The index a query wants on one table, and why the ones it has do not serve: a port of the Node
/// query-profiler's advisor for PostgreSQL. A B-tree finds rows by the columns it starts with, so
/// the index it wants lists equality columns first, then the sort, then one range.
/// </summary>
internal static class IndexAdvisor
{
    private const int MostColumns = 4;
    // PostgreSQL's limit on a name.
    private const int NameLength = 63;

    // How a query uses an index key: = compares in the column's collation, a range or ORDER BY
    // needs the column's order too, and LIKE with a fixed start only its characters.
    private enum KeyUse
    {
        Compare,
        Order,
        Match,
    }

    /// <summary>The index this query wants, or null when no condition or sort can use one, or an index already serves it.</summary>
    public static IndexAdvice? Advise(AdviceInput input)
    {
        var columns = Wanted(input);
        if (columns.IsEmpty)
            return null;
        var served = input.Ordered.Any(index => LookupUses(input, columns, index) is { } uses && UnfitKey(input, index, uses) is null);
        return served ? null : Write(input.Table, columns);
    }

    /// <summary>The index that would find the rows but for how its first key holds the column. Null when an index serves.</summary>
    public static (CatalogIndex Index, KeyMisfit Key)? MisfitLookup(AdviceInput input)
    {
        var columns = Wanted(input);
        if (Advise(input) is null)
            return null;
        foreach (var index in input.Ordered)
            if (LookupUses(input, columns, index) is { } uses && UnfitKey(input, index, uses) is { } key)
                return (index, key);
        return null;
    }

    /// <summary>The index that would give the rows already sorted, when ORDER BY is on this table and none does.</summary>
    public static IndexAdvice? AdviseSort(AdviceInput input)
    {
        if (SortLayout(input) is not { } layout)
            return null;
        return input.Ordered.Any(index => layout.SortsBy(index) && UnfitKey(input, index, layout.Uses) is null)
            ? null
            : Write(input.Table, layout.Columns);
    }

    /// <summary>The index that would give the rows sorted but for how a key holds its column. Null when an index serves.</summary>
    public static (CatalogIndex Index, KeyMisfit Key)? MisfitSort(AdviceInput input)
    {
        if (SortLayout(input) is not { } layout || AdviseSort(input) is null)
            return null;
        foreach (var index in input.Ordered.Where(layout.SortsBy))
            if (UnfitKey(input, index, layout.Uses) is { } key)
                return (index, key);
        return null;
    }

    /// <summary>The columns an index on this table would use for the query, in the order it should list them.</summary>
    public static ImmutableArray<IndexColumn> Wanted(AdviceInput input)
    {
        var (equalities, sorts, ranges, _) = Parts(input);
        IEnumerable<IndexColumn> all = [.. equalities.Select(name => new IndexColumn(name)), .. sorts, .. ranges.Take(1).Select(name => new IndexColumn(name))];
        return [.. all.DistinctBy(c => c.Name).Take(MostColumns)];
    }

    /// <summary>
    /// Some condition an index could use to find fewer rows: an equality, a join's, a range or a
    /// fixed start. An ORDER BY alone wants every row, which reading them all and sorting often serves best.
    /// </summary>
    public static bool Narrows(AdviceInput input)
    {
        var (equalities, _, ranges, _) = Parts(input);
        return equalities.Count > 0 || ranges.Count > 0;
    }

    /// <summary>LIKE 'abc%', which an index can read as a range, unlike LIKE '%abc'.</summary>
    public static bool PrefixPattern(SqlCondition condition, Func<SqlOperand, string?> text) =>
        condition is { Operator: "LIKE", Negated: false } && text(condition.Value) is { Length: > 0 } pattern && pattern[0] is not ('%' or '_');

    /// <summary>
    /// A LIKE 'abc%' that a plain index cannot read as a range, because the column sorts by a
    /// language's rules, and no index of its table serves: with the index that leads with the column, if any.
    /// </summary>
    public static (string Column, string? Type, CatalogIndex? Leading)? UnservedPrefix(SqlCondition condition, Func<SqlOperand, string?> text, CatalogTable table)
    {
        if (!PrefixPattern(condition, text) || !HintRules.Usable(condition.Wrapper))
            return null;
        var column = table.Column(condition.Column.Name);
        if (PlainServesLike(column))
            return null;
        var leading = table.Indexes.Where(i => i.Ordered && i.Columns[0] == condition.Column.Name).ToList();
        if (leading.Any(index => ServesLike(index, column)))
            return null;
        return (condition.Column.Name, column?.Type, leading.FirstOrDefault());
    }

    /// <summary>The operator class that lets a B-tree serve LIKE on a column of this type.</summary>
    public static string PatternClass(string? type) =>
        type is null ? "text_pattern_ops"
        : type.StartsWith("character varying", StringComparison.Ordinal) ? "varchar_pattern_ops"
        : type.StartsWith("character", StringComparison.Ordinal) || type.StartsWith("bpchar", StringComparison.Ordinal) ? "bpchar_pattern_ops"
        : "text_pattern_ops";

    public static IndexAdvice Write(CatalogTable table, IEnumerable<IndexColumn> wanted)
    {
        ImmutableArray<IndexColumn> columns = [.. wanted];
        var name = $"IX_{table.Name}_{string.Join("_", columns.Select(c => c.Name))}";
        name = name[..Math.Min(name.Length, NameLength)];
        var parts = columns.Select(c => Quote(c.Name) + (c.Descending ? " DESC" : ""));
        return new IndexAdvice(table.Schema, table.Name, columns, name, $"CREATE INDEX {Quote(name)} ON {Quote(table.Schema)}.{Quote(table.Name)} ({string.Join(", ", parts)});");
    }

    public static string Quote(string identifier) => $"\"{identifier.Replace("\"", "\"\"", StringComparison.Ordinal)}\"";

    // With equality columns, only an index that starts with one finds the rows well.
    private static ImmutableArray<KeyUse>? LookupUses(AdviceInput input, ImmutableArray<IndexColumn> columns, CatalogIndex index)
    {
        var (equalities, _, _, inOrder) = Parts(input);
        var usable = equalities.Count > 0 ? [.. equalities] : columns.Select(c => c.Name).ToHashSet();
        var first = index.Columns.FirstOrDefault() ?? "";
        if (!usable.Contains(first))
            return null;
        if (equalities.Contains(first))
            return [KeyUse.Compare];
        return [inOrder.Contains(first) ? KeyUse.Order : KeyUse.Match];
    }

    private sealed record Layout(ImmutableArray<IndexColumn> Columns, ImmutableArray<KeyUse> Uses, Func<CatalogIndex, bool> SortsBy);

    // The columns an index needs to give the rows sorted, how the query uses each key, and whether an index has them in that order.
    private static Layout? SortLayout(AdviceInput input)
    {
        var columns = Wanted(input);
        var sortAt = columns.Select((c, at) => (c, at)).FirstOrDefault(p => input.OrderBy.Any(k => k.Column?.Name == p.c.Name), (null!, -1)).at;
        if (sortAt < 0)
            return null;
        var leading = columns.Take(sortAt).Select(c => c.Name).ToHashSet();
        List<string> sort = [.. columns.Skip(sortAt).Where(c => input.OrderBy.Any(k => k.Column?.Name == c.Name)).Select(c => c.Name)];
        bool SortsBy(CatalogIndex index) =>
            leading.All(index.Columns.Take(leading.Count).Contains) && sort.SequenceEqual(index.Columns.Skip(leading.Count).Take(sort.Count));
        return new Layout(
            [.. columns.Take(sortAt + sort.Count)],
            [.. leading.Select(_ => KeyUse.Compare), .. sort.Select(_ => KeyUse.Order)],
            SortsBy);
    }

    // The equality, sort and range columns on this table, and the ones needed in the column's order: a range's and the sort's, not a LIKE's.
    private static (List<string> Equalities, List<IndexColumn> Sorts, List<string> Ranges, List<string> InOrder) Parts(AdviceInput input)
    {
        bool Same(string? table) => table == input.Table.Name;
        List<string> filters = [], joins = [], ranges = [], compared = [];
        foreach (var condition in input.Conditions)
        {
            if (condition.Alternative)
                continue;
            var own = Same(condition.Column.Table) && HintRules.Usable(condition.Wrapper);
            // a.x = b.y helps an index on whichever side is this table.
            if (condition is { Kind: ConditionKind.Equality, Value: { Kind: OperandKind.Column, Selected: { } other } })
            {
                if (own && !Same(other.Table))
                    joins.Add(condition.Column.Name);
                else if (!own && Same(other.Table))
                    joins.Add(other.Name);
                continue;
            }
            if (!own)
                continue;
            if (condition.Kind is ConditionKind.Equality or ConditionKind.Null)
                filters.Add(condition.Column.Name);
            else if (condition.Kind == ConditionKind.Range || (PrefixPattern(condition, input.Text) && PlainServesLike(input.Table.Column(condition.Column.Name))))
                ranges.Add(condition.Column.Name);
            if (condition.Kind == ConditionKind.Range)
                compared.Add(condition.Column.Name);
        }
        List<string> equalities = [.. filters.Concat(input.Joins ? joins : []).Distinct()];
        List<IndexColumn> sorts = input.OrderBy.All(k => k.Column is not null && Same(k.Column.Table))
            ? [.. input.OrderBy.Select(k => new IndexColumn(k.Column!.Name, k.Descending))]
            : [];
        return (equalities, sorts, ranges, [.. compared.Concat(sorts.Select(s => s.Name)).Distinct()]);
    }

    // How the key part at `at` holds its column otherwise than the query compares it: another collation, or a *_pattern_ops class.
    private static KeyMisfit? Misfit(CatalogTable table, CatalogIndex index, int at)
    {
        var name = at < index.Columns.Length ? index.Columns[at] : "";
        var own = table.Column(name)?.Collation;
        var key = at < index.Collations.Length ? index.Collations[at] : null;
        if (key is not null && own is not null && key.Name != own.Name)
            return new KeyMisfit(name, Collation: key.Name, ColumnCollation: own.Name);
        var operatorClass = at < index.OperatorClasses.Length ? index.OperatorClasses[at] : null;
        return operatorClass?.EndsWith("_pattern_ops", StringComparison.Ordinal) == true ? new KeyMisfit(name, OperatorClass: operatorClass) : null;
    }

    private static KeyMisfit? UnfitKey(AdviceInput input, CatalogIndex index, ImmutableArray<KeyUse> uses)
    {
        for (var at = 0; at < uses.Length; at++)
        {
            if (Misfit(input.Table, index, at) is not { } misfit)
                continue;
            if (uses[at] == KeyUse.Order)
                return misfit;
            if (misfit.Collation is null)
                continue;
            // LIKE with a fixed start reads a range of any key that sorts by bytes.
            if (uses[at] == KeyUse.Match && !(at < index.Collations.Length && index.Collations[at]?.ByLanguage == true))
                continue;
            return misfit;
        }
        return null;
    }

    // A plain B-tree finds a fixed start only when the column sorts by bytes or code points.
    private static bool PlainServesLike(CatalogColumn? column) => column?.Collation?.ByLanguage != true;

    private static bool ServesLike(CatalogIndex index, CatalogColumn? column) =>
        PlainServesLike(column)
        || index.OperatorClasses.FirstOrDefault()?.EndsWith("_pattern_ops", StringComparison.Ordinal) == true
        || index.Collations.FirstOrDefault()?.ByLanguage != true;
}
