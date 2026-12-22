using System.Collections.Immutable;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using static EFQueryProfiler.Analysis.SqlStatement;

namespace EFQueryProfiler.Analysis;

/// <summary>
/// The collections a query loads side by side, as two Includes do: the database returns every
/// combination of their rows. One inside another, as ThenInclude loads it, multiplies nothing.
/// </summary>
internal sealed class JoinedCollections
{
    private static readonly HashSet<string> AfterFrom = new(
        ["WHERE", "GROUP", "HAVING", "ORDER", "LIMIT", "OFFSET", "FETCH", "UNION", "INTERSECT", "EXCEPT", "WINDOW", "FOR"],
        StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> JoinWords = new(
        ["JOIN", "LEFT", "RIGHT", "INNER", "FULL", "CROSS", "NATURAL"],
        StringComparer.OrdinalIgnoreCase);

    private readonly List<SqlToken> _t;
    private readonly int[] _depth;
    private readonly IModel _model;

    private sealed record Column(string Alias, string Name);

    /// <param name="Derived">The SELECT in parentheses it reads, when it is not a table.</param>
    private sealed record Source(string Alias, string? Table, Block? Derived, bool Left, List<(Column One, Column Other)> On);

    private sealed record Block(List<List<SqlToken>> Selected, List<Source> Sources, List<List<SqlToken>> Where, List<List<SqlToken>> OrderBy, bool OneRow)
    {
        public Source? Find(string alias) => Sources.Find(s => s.Alias == alias);

        public bool OrdersBy(string alias) => OrderBy.Exists(key => key is [var a, { Value: "." }, ..] && Name(a) == alias);
    }

    private sealed record Collection(string Alias, string Parent, string Name);

    private JoinedCollections(string sql, IModel model)
    {
        _t = SqlTokenizer.Tokenize(sql).Where(x => x.Kind is not (SqlTokenKind.Whitespace or SqlTokenKind.Comment)).ToList();
        _depth = Depths(_t);
        _model = model;
    }

    /// <summary>Their names in the EF Core model; empty when fewer than two are side by side.</summary>
    public static ImmutableArray<string> SideBySide(string sql, IModel model)
    {
        var reader = new JoinedCollections(sql, model);
        return reader._t is [var first, ..] && Is(first, "SELECT") ? reader.In(reader.Read(0), ordered: false) : [];
    }

    private ImmutableArray<string> In(Block block, bool ordered)
    {
        var collections = block.Sources.Select(s => CollectionOf(s, block)).OfType<Collection>().ToList();
        var beside = collections.Where(a => collections.Exists(b => a != b && !Under(a, b) && !Under(b, a))).ToList();
        // EF Core sorts by each collection's key, except the last one's, to put the lists together again.
        // Joins the app wrote itself lack that order, and there every combination is what it asked for.
        if (beside.Count > 1 && (ordered || beside.SkipLast(1).All(c => block.OrdersBy(c.Alias))))
            return [.. beside.Select(c => c.Name)];

        foreach (var source in block.Sources)
            if (source is { Left: true, Derived: { } derived } && (ordered || block.OrdersBy(source.Alias)) && In(derived, ordered: true) is { IsEmpty: false } inside)
                return inside;
        return [];

        bool Under(Collection inner, Collection outer)
        {
            var seen = new HashSet<string>();
            for (var alias = inner.Alias; alias is not null && seen.Add(alias); alias = block.Find(alias) is { } source ? ParentOf(source) : null)
                if (alias == outer.Alias)
                    return true;
            return false;
        }
    }

    private static string? ParentOf(Source source) =>
        Pairs(source).Select(pair => pair.Outer.Alias).FirstOrDefault();

    /// <summary>A source joined by a foreign key that many of its rows can share.</summary>
    private Collection? CollectionOf(Source source, Block block)
    {
        if (!source.Left || source.Derived is { OneRow: true } || ParentOf(source) is not { } parent)
            return null;
        var keys = Pairs(source)
            .Where(pair => pair.Outer.Alias == parent)
            .Select(pair => (Inner: Resolve(pair.Inner, pair.Scope ?? block), Outer: Resolve(pair.Outer, block)))
            .Where(pair => pair.Inner is not null && pair.Outer is not null)
            .Select(pair => (Inner: pair.Inner!.Value, Outer: pair.Outer!.Value))
            .ToList();
        var foreignKey = _model.GetRelationalModel().Tables
            .SelectMany(table => table.ForeignKeyConstraints)
            .Where(fk => fk.Columns.Select((column, i) => ((fk.Table.Name, column.Name), (fk.PrincipalTable.Name, fk.PrincipalColumns[i].Name))).All(keys.Contains))
            .SelectMany(fk => fk.MappedForeignKeys)
            .FirstOrDefault(fk => !fk.IsUnique);
        if (foreignKey is null)
            return null;
        var name = foreignKey.PrincipalToDependent?.Name
            ?? foreignKey.PrincipalEntityType.GetSkipNavigations().FirstOrDefault(n => n.ForeignKey == foreignKey)?.Name
            ?? foreignKey.DeclaringEntityType.ClrType.Name;
        return new Collection(source.Alias, parent, name);
    }

    /// <summary>The columns that tie a source to the ones before it: in its ON or, for a LATERAL, in the WHERE inside it.</summary>
    /// <returns>Scope is the block that names the inner column, when it is not the source's own.</returns>
    private static IEnumerable<(Column Inner, Column Outer, Block? Scope)> Pairs(Source source)
    {
        var tied = source.On
            .Where(on => on.One.Alias == source.Alias != (on.Other.Alias == source.Alias))
            .Select(on => on.One.Alias == source.Alias ? (on.One, on.Other, (Block?)null) : (on.Other, on.One, null))
            .ToList();
        for (var block = source.Derived; tied.Count == 0 && block is not null; block = block.Sources is [var first, ..] ? first.Derived : null)
        {
            var scope = block;
            tied.AddRange(Equalities(scope.Where)
                .Where(x => scope.Find(x.One.Alias) is null != scope.Find(x.Other.Alias) is null)
                .Select(x => scope.Find(x.One.Alias) is null ? (x.Other, x.One, (Block?)scope) : (x.One, x.Other, scope)));
        }
        return tied;
    }

    /// <summary>The table and column behind a name, through the SELECTs in parentheses that pass it on.</summary>
    private static (string Table, string Column)? Resolve(Column column, Block block)
    {
        var source = block.Find(column.Alias);
        if (source?.Table is { } table)
            return (table, column.Name);
        if (source?.Derived is not { } derived)
            return null;
        foreach (var item in derived.Selected)
            if (item is [var a, { Value: "." }, var c, ..] && (item.Count == 3 || (item.Count == 5 && Is(item[3], "AS"))) && Name(item[^1]) == column.Name)
                return Resolve(new Column(Name(a), Name(c)), derived);
        return null;
    }

    private static List<(Column One, Column Other)> Equalities(IEnumerable<List<SqlToken>> conditions) =>
    [
        .. conditions
            .Where(c => c is [_, { Value: "." }, _, { Value: "=" }, _, { Value: "." }, _])
            .Select(c => (new Column(Name(c[0]), Name(c[2])), new Column(Name(c[4]), Name(c[6])))),
    ];

    private Block Read(int select)
    {
        var level = _depth[select];
        var end = select + 1;
        while (end < _t.Count && _depth[end] >= level && !(_depth[end] == level && (_t[end].Value == ";" || Is(_t[end], "UNION") || Is(_t[end], "INTERSECT") || Is(_t[end], "EXCEPT"))))
            end++;
        var from = Find("FROM", select + 1);
        if (from < 0)
            return new Block([], [], [], [], OneRow: false);
        var where = Find("WHERE", from);
        var order = Find("ORDER", from);
        var limit = Find("LIMIT", from);
        List<List<SqlToken>> conditions = where < 0 ? [] : [.. Split(_t, _depth, where + 1, ClauseEnd(where), level, "AND")];

        // FirstOrDefault() in a projection joins one row for each parent: LIMIT 1, or row number 1.
        var oneRow = (limit >= 0 && limit + 1 < end && _t[limit + 1].Value == "1" && ClauseEnd(limit) == limit + 2)
            || conditions.Exists(c => c is [_, { Value: "." }, var row, { Value: "<" }, { Value: "=" }, { Value: "1" }] && Name(row) == "row");
        return new Block(
            [.. Split(_t, _depth, select + 1, from, level, ",")],
            ReadSources(from + 1, ClauseEnd(from), level),
            conditions,
            order < 0 ? [] : [.. Split(_t, _depth, order + 2, ClauseEnd(order), level, ",")],
            oneRow);

        int Find(string word, int start)
        {
            for (var i = start; i < end; i++)
                if (_depth[i] == level && Is(_t[i], word))
                    return i;
            return -1;
        }

        int ClauseEnd(int at)
        {
            for (var i = at + 1; i < end; i++)
                if (_depth[i] == level && _t[i].Kind == SqlTokenKind.Word && AfterFrom.Contains(_t[i].Value))
                    return i;
            return end;
        }
    }

    private List<Source> ReadSources(int start, int end, int level)
    {
        var sources = new List<Source>();
        for (var i = start; i < end; i++)
        {
            var left = false;
            for (; i < end && _t[i].Kind == SqlTokenKind.Word && (JoinWords.Contains(_t[i].Value) || Is(_t[i], "OUTER") || Is(_t[i], "LATERAL")); i++)
                left |= Is(_t[i], "LEFT");
            var stop = i;
            while (stop < end && !(_depth[stop] == level && (_t[stop].Value == "," || (_t[stop].Kind == SqlTokenKind.Word && JoinWords.Contains(_t[stop].Value)))))
                stop++;
            if (ReadSource(i, stop, level, left) is { } source)
                sources.Add(source);
            i = stop < end && _t[stop].Value == "," ? stop : stop - 1;
        }
        return sources;
    }

    // "Schema"."Table" AS alias ON …, or (SELECT …) AS alias ON …
    private Source? ReadSource(int start, int end, int level, bool left)
    {
        var on = start;
        while (on < end && !(_depth[on] == level && Is(_t[on], "ON")))
            on++;
        if (on - start < 1 || !IsName(_t[on - 1]))
            return null;
        var equalities = on < end ? Equalities(Split(_t, _depth, on + 1, end, level, "AND")) : [];
        if (_t[start].Value == "(")
            return Is(_t[start + 1], "SELECT") ? new Source(Name(_t[on - 1]), null, Read(start + 1), left, equalities) : null;
        var name = start;
        while (name + 2 < on && _t[name + 1].Value == ".")
            name += 2;
        return new Source(Name(_t[on - 1]), Name(_t[name]), null, left, equalities);
    }
}
