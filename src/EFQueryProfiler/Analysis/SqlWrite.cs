using System.Collections.Immutable;

namespace EFQueryProfiler.Analysis;

internal enum WriteKind
{
    Insert,
    Update,
    Delete,
}

/// <summary>A value an UPDATE sets: a parameter, or an expression of the SQL itself, the same every time.</summary>
internal sealed record SetValue(string Column, string? Parameter);

/// <summary>
/// One INSERT, UPDATE or DELETE as EF Core writes it, from SaveChanges or ExecuteUpdate and ExecuteDelete:
/// the table, what an UPDATE sets, and the keys it filters on. Several statements in one command are not read.
/// </summary>
internal sealed record SqlWrite(
    WriteKind Kind,
    string Table,
    ImmutableArray<SetValue> Sets,
    ImmutableArray<(string Column, string Parameter)> Keys,
    bool OtherFilters)
{
    public static SqlWrite? Parse(string sql)
    {
        var t = SqlTokenizer.Tokenize(sql).Where(x => x.Kind is not (SqlTokenKind.Whitespace or SqlTokenKind.Comment)).ToList();
        if (t.FindIndex(x => x.Value == ";") is var end and >= 0)
        {
            if (end != t.Count - 1)
                return null;
            t.RemoveAt(end);
        }
        if (t.Count < 3)
            return null;
        var depth = SqlStatement.Depths(t);
        WriteKind kind;
        int at;
        if (SqlStatement.Is(t[0], "INSERT") && SqlStatement.Is(t[1], "INTO"))
            (kind, at) = (WriteKind.Insert, 2);
        else if (SqlStatement.Is(t[0], "UPDATE"))
            (kind, at) = (WriteKind.Update, 1);
        else if (SqlStatement.Is(t[0], "DELETE") && SqlStatement.Is(t[1], "FROM"))
            (kind, at) = (WriteKind.Delete, 2);
        else
            return null;
        if (!SqlStatement.IsName(t[at]))
            return null;
        while (at + 2 < t.Count && t[at + 1].Value == "." && SqlStatement.IsName(t[at + 2]))
            at += 2;
        var table = SqlStatement.Name(t[at]);
        var next = at + 1;
        if (next < t.Count && SqlStatement.Is(t[next], "AS"))
            next++;
        var alias = next < t.Count && SqlStatement.IsName(t[next]) && !SqlStatement.Is(t[next], "SET") && !SqlStatement.Is(t[next], "WHERE")
            && t[next].Kind != SqlTokenKind.Symbol ? SqlStatement.Name(t[next]) : null;
        if (kind == WriteKind.Insert)
            return new SqlWrite(WriteKind.Insert, table, [], [], false);

        var where = t.FindIndex(x => SqlStatement.Is(x, "WHERE"));
        var stop = t.FindIndex(x => SqlStatement.Is(x, "RETURNING"));
        if (stop < 0)
            stop = t.Count;
        var sets = ImmutableArray.CreateBuilder<SetValue>();
        if (kind == WriteKind.Update)
        {
            var set = t.FindIndex(x => SqlStatement.Is(x, "SET"));
            if (set < 0)
                return null;
            foreach (var item in SqlStatement.Split(t, depth, set + 1, where < 0 ? stop : where, 0, ","))
            {
                if (item is not [var column, { Value: "=" }, .. var value] || !SqlStatement.IsName(column))
                    return null;
                sets.Add(new SetValue(SqlStatement.Name(column), value is [{ Kind: SqlTokenKind.Parameter } p] ? p.Value : null));
            }
        }

        var keys = ImmutableArray.CreateBuilder<(string, string)>();
        var otherFilters = false;
        if (where >= 0)
            foreach (var condition in SqlStatement.Split(t, depth, where + 1, stop, 0, "AND"))
            {
                if (Key(condition, alias) is { } key && !condition.Any(x => SqlStatement.Is(x, "OR")))
                    keys.Add(key);
                else
                    otherFilters = true;
            }
        return new SqlWrite(kind, table, sets.ToImmutable(), keys.ToImmutable(), otherFilters);
    }

    private static (string, string)? Key(List<SqlToken> c, string? alias)
    {
        // SaveChanges writes bare column names; ExecuteUpdate and ExecuteDelete qualify them with the alias.
        if (alias is not null && c is [var a, { Value: "." }, .. var rest] && SqlStatement.Name(a) == alias)
            c = rest;
        return c switch
        {
            [var column, { Value: "=" }, { Kind: SqlTokenKind.Parameter } p] when SqlStatement.IsName(column) => (SqlStatement.Name(column), p.Value),
            _ => null,
        };
    }
}
