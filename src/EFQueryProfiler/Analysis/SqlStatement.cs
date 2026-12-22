using System.Collections.Immutable;

namespace EFQueryProfiler.Analysis;

internal enum SelectKind
{
    Columns,
    Count,
    Exists,
    Other,
}

internal sealed record OrderColumn(string Column, bool Descending);

/// <summary>
/// The parts of a single-table SELECT that EF Core generates for one LINQ query: enough to tell
/// what a repeated statement looks up, reads and orders by. Joins and set operations are not read.
/// </summary>
/// <param name="OtherOrder">Whether it orders by something other than its table's columns, which Order leaves out.</param>
/// <param name="Limit">The number or parameter after LIMIT; empty for an expression, null without one. Offset likewise.</param>
internal sealed record SqlStatement(
    string Table,
    SelectKind Select,
    ImmutableArray<string> Columns,
    ImmutableArray<(string Column, string Parameter)> Keys,
    bool OtherFilters,
    ImmutableArray<OrderColumn> Order,
    bool OtherOrder,
    string? Limit,
    string? Offset)
{
    public bool Limited => Limit is not null;

    private static readonly HashSet<string> Clauses =
        new(["WHERE", "ORDER", "LIMIT", "OFFSET", "GROUP", "HAVING", "FOR", "INNER", "LEFT", "RIGHT", "FULL", "CROSS", "JOIN", "WINDOW"], StringComparer.OrdinalIgnoreCase);

    public static bool HasJoin(string sql) => SqlTokenizer.Tokenize(sql).Any(t => Is(t, "JOIN"));

    public static SqlStatement? Parse(string sql)
    {
        var t = SqlTokenizer.Tokenize(sql).Where(x => x.Kind is not (SqlTokenKind.Whitespace or SqlTokenKind.Comment)).ToList();
        if (t is not [var first, ..] || !Is(first, "SELECT") || t.Any(x => Is(x, "JOIN") || Is(x, "UNION") || Is(x, "INTERSECT") || Is(x, "EXCEPT")))
            return null;
        var depth = Depths(t);

        var from = t.FindIndex(x => Is(x, "FROM"));
        if (from < 0 || from + 1 >= t.Count || !IsName(t[from + 1]))
            return null;
        var end = from + 1;
        while (end + 2 < t.Count && t[end + 1].Value == "." && IsName(t[end + 2]))
            end += 2;
        var table = Name(t[end]);
        var next = end + 1;
        if (next < t.Count && Is(t[next], "AS"))
            next++;
        var alias = next < t.Count && IsName(t[next]) && !Clauses.Contains(t[next].Value) ? Name(t[next]) : table;

        var selectEnd = t.FindIndex(1, x => Is(x, "FROM"));
        if (selectEnd < 0 || depth[selectEnd] != 0)
            selectEnd = t.Count;
        var (select, columns) = Selected(t, depth, 1, selectEnd, alias);

        var level = depth[from];
        var where = t.FindIndex(from, x => Is(x, "WHERE"));
        var keys = ImmutableArray.CreateBuilder<(string, string)>();
        var otherFilters = false;
        if (where >= 0 && depth[where] == level)
        {
            var stop = where + 1;
            while (stop < t.Count && depth[stop] >= level && !(depth[stop] == level && Clauses.Contains(t[stop].Value)))
                stop++;
            foreach (var condition in Split(t, depth, where + 1, stop, level, "AND"))
            {
                if (Key(condition, alias) is { } key && !condition.Any(x => Is(x, "OR")))
                    keys.Add(key);
                else
                    otherFilters = true;
            }
        }

        var order = ImmutableArray.CreateBuilder<OrderColumn>();
        var otherOrder = false;
        var orderAt = t.FindIndex(x => Is(x, "ORDER"));
        if (orderAt >= 0 && depth[orderAt] == 0 && orderAt + 1 < t.Count && Is(t[orderAt + 1], "BY"))
        {
            var stop = orderAt + 2;
            while (stop < t.Count && !(depth[stop] == 0 && (Is(t[stop], "LIMIT") || Is(t[stop], "OFFSET"))))
                stop++;
            foreach (var item in Split(t, depth, orderAt + 2, stop, 0, ","))
            {
                if (item is [var a, { Value: "." }, var c, ..] && Name(a) == alias && IsName(c))
                    order.Add(new OrderColumn(Name(c), item.Any(x => Is(x, "DESC"))));
                else
                {
                    order.Clear();
                    otherOrder = true;
                    break;
                }
            }
        }

        return new SqlStatement(
            table, select, columns, keys.ToImmutable(), otherFilters, order.ToImmutable(), otherOrder, After("LIMIT"), After("OFFSET"));

        string? After(string clause)
        {
            var at = t.FindIndex(x => Is(x, clause));
            if (at < 0 || depth[at] != 0)
                return null;
            var alone = at + 2 >= t.Count || t[at + 2].Value == ";" || Clauses.Contains(t[at + 2].Value);
            return alone && at + 1 < t.Count && t[at + 1].Kind is SqlTokenKind.Number or SqlTokenKind.Parameter ? t[at + 1].Value : "";
        }
    }

    /// <summary>A key lookup: <c>alias."Column" = @parameter</c>, either way round.</summary>
    private static (string, string)? Key(List<SqlToken> c, string alias) => c switch
    {
        [var a, { Value: "." }, var column, { Value: "=" }, { Kind: SqlTokenKind.Parameter } p] when Name(a) == alias && IsName(column) => (Name(column), p.Value),
        [{ Kind: SqlTokenKind.Parameter } p, { Value: "=" }, var a, { Value: "." }, var column] when Name(a) == alias && IsName(column) => (Name(column), p.Value),
        _ => null,
    };

    private static (SelectKind, ImmutableArray<string>) Selected(List<SqlToken> t, int[] depth, int start, int end, string alias)
    {
        if (start >= end)
            return (SelectKind.Other, []);
        if (Is(t[start], "EXISTS"))
            return (SelectKind.Exists, []);
        if (Is(t[start], "count") && start + 1 < end && t[start + 1].Value == "(")
            return (SelectKind.Count, []);
        var columns = ImmutableArray.CreateBuilder<string>();
        foreach (var item in Split(t, depth, start, end, 0, ","))
        {
            if (item is [var a, { Value: "." }, var c, ..] && Name(a) == alias && IsName(c) && (item.Count == 3 || item.Count == 5 && Is(item[3], "AS")))
                columns.Add(Name(c));
            else
                return (SelectKind.Other, []);
        }
        return (SelectKind.Columns, columns.ToImmutable());
    }

    internal static IEnumerable<List<SqlToken>> Split(List<SqlToken> t, int[] depth, int start, int end, int level, string separator)
    {
        var part = new List<SqlToken>();
        for (var i = start; i < end; i++)
        {
            if (depth[i] == level && (separator == "," ? t[i].Value == "," : Is(t[i], separator)))
            {
                yield return part;
                part = [];
            }
            else
                part.Add(t[i]);
        }
        if (part.Count > 0)
            yield return part;
    }

    internal static int[] Depths(List<SqlToken> t)
    {
        var depths = new int[t.Count];
        var depth = 0;
        for (var i = 0; i < t.Count; i++)
        {
            if (t[i].Value == ")")
                depth--;
            depths[i] = depth;
            if (t[i].Value == "(")
                depth++;
        }
        return depths;
    }

    internal static bool Is(SqlToken token, string word) =>
        token.Kind == SqlTokenKind.Word && token.Value.Equals(word, StringComparison.OrdinalIgnoreCase);

    internal static bool IsName(SqlToken token) => token.Kind is SqlTokenKind.Word or SqlTokenKind.QuotedIdentifier;

    internal static string Name(SqlToken token) =>
        token.Kind == SqlTokenKind.QuotedIdentifier ? token.Value[1..^1].Replace("\"\"", "\"", StringComparison.Ordinal) : token.Value;
}
