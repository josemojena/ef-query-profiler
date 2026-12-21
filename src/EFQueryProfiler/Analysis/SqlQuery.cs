using System.Collections.Immutable;
using static EFQueryProfiler.Analysis.SqlStatement;

namespace EFQueryProfiler.Analysis;

internal enum SqlQueryKind
{
    Select,
    Insert,
    Update,
    Delete,
    Other,
}

internal enum OperandKind
{
    Parameter,
    Text,
    Number,
    Null,
    /// <summary>One array parameter, as EF Core sends a list to PostgreSQL: <c>= ANY (@ids)</c>.</summary>
    Array,
    /// <summary>Values written in the SQL: <c>IN (1, 2, NULL)</c>.</summary>
    List,
    Subquery,
    Column,
    Other,
}

internal enum SqlClause
{
    Where,
    Join,
}

/// <summary>How an index can use a condition: find equal values, read a range, match a pattern, or none of these.</summary>
internal enum ConditionKind
{
    Equality,
    Range,
    Pattern,
    Negation,
    Null,
    Other,
}

/// <param name="Text">The parameter's or array's bare name, or the literal as it appears.</param>
/// <param name="Selected">For a subquery that selects one column, that column.</param>
internal sealed record SqlOperand(OperandKind Kind, string Text = "", int Count = 0, bool HasNull = false, SqlColumn? Selected = null);

internal sealed record SqlColumn(string? Table, string Name);

/// <param name="Wrapper">What the column is wrapped in: a function such as lower, or a cast such as ::int.</param>
/// <param name="Expression">The left side as written, without its table alias.</param>
/// <param name="Alternative">One side of an OR.</param>
internal sealed record SqlCondition(
    SqlColumn Column,
    string? Wrapper,
    string Expression,
    string Operator,
    SqlOperand Value,
    bool Negated,
    bool Alternative,
    SqlClause Clause = SqlClause.Where)
{
    public ConditionKind Kind => Operator switch
    {
        "IS NULL" => Negated ? ConditionKind.Negation : ConditionKind.Null,
        // A B-tree index finds the rows that are not NULL as a range.
        "IS NOT NULL" => Negated ? ConditionKind.Null : ConditionKind.Range,
        _ when Negated || Operator is "<>" or "!=" or "<> ALL" or "IS DISTINCT FROM" => ConditionKind.Negation,
        "=" or "IN" or "= ANY" or "IS NOT DISTINCT FROM" => ConditionKind.Equality,
        "<" or "<=" or ">" or ">=" or "BETWEEN" => ConditionKind.Range,
        "LIKE" or "ILIKE" => ConditionKind.Pattern,
        _ when Operator.StartsWith('~') => ConditionKind.Pattern,
        _ => ConditionKind.Other,
    };
}

/// <param name="Column">The column it sorts by, when the key is a plain column.</param>
internal sealed record SqlOrderKey(SqlColumn? Column, string Expression, bool Descending = false);

/// <summary>One SELECT, or the UPDATE or DELETE itself, at its own depth in the statement.</summary>
/// <param name="Joins">The conditions of its JOIN … ON, apart from its WHERE's.</param>
/// <param name="CountOnly">It selects one count(…) and nothing else.</param>
internal sealed record SqlBlock(
    SqlQueryKind Kind,
    ImmutableArray<string> Tables,
    ImmutableArray<SqlCondition> Conditions,
    bool Filtered,
    ImmutableArray<SqlOrderKey> OrderBy,
    SqlOperand? Limit,
    SqlOperand? Offset,
    ImmutableArray<SqlCondition> Joins = default,
    bool CountOnly = false);

/// <summary>
/// The parts of a statement the hints look at: for every query block its tables, its WHERE
/// conditions, its order and its paging. Comments and text never count as SQL: the tokenizer
/// tells them apart, so a word inside either is not a clause.
/// </summary>
internal sealed record SqlQuery(SqlQueryKind Kind, ImmutableArray<SqlBlock> Blocks)
{
    private static readonly HashSet<string> Clauses = new(
        ["FROM", "WHERE", "GROUP", "HAVING", "ORDER", "LIMIT", "OFFSET", "RETURNING", "UNION", "INTERSECT", "EXCEPT", "WINDOW", "FOR", "SET", "VALUES"],
        StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> JoinWords = new(
        ["JOIN", "LEFT", "RIGHT", "INNER", "FULL", "CROSS", "NATURAL", "LATERAL"],
        StringComparer.OrdinalIgnoreCase);

    private static readonly HashSet<string> NotAliases = new(
        ["WHERE", "JOIN", "LEFT", "RIGHT", "INNER", "OUTER", "FULL", "CROSS", "ON", "SET", "ORDER", "GROUP", "LIMIT", "OFFSET", "RETURNING", "USING", "LATERAL", "UNION", "HAVING", "WINDOW", "FOR", "VALUES", "AS"],
        StringComparer.OrdinalIgnoreCase);

    public SqlBlock Main => Blocks[0];

    public static SqlQuery Parse(string sql)
    {
        var t = SqlTokenizer.Tokenize(sql).Where(x => x.Kind is not (SqlTokenKind.Whitespace or SqlTokenKind.Comment)).ToList();
        if (t.Count == 0)
            return new SqlQuery(SqlQueryKind.Other, [new SqlBlock(SqlQueryKind.Other, [], [], false, [], null, null, [])]);
        var reader = new Reader(t);
        var kind = KindOf(t[0]);
        var blocks = new List<SqlBlock>();
        for (var i = 0; i < t.Count; i++)
            if (Is(t[i], "SELECT") || (i == 0 && kind is SqlQueryKind.Update or SqlQueryKind.Delete))
                blocks.Add(reader.Block(i, i == 0 ? kind : SqlQueryKind.Select));
        if (blocks.Count == 0 || kind is not SqlQueryKind.Select and not SqlQueryKind.Update and not SqlQueryKind.Delete)
            blocks.Insert(0, new SqlBlock(kind, [], [], false, [], null, null, []));
        return new SqlQuery(kind, [.. blocks]);
    }

    private static SqlQueryKind KindOf(SqlToken first) =>
        Is(first, "SELECT") || Is(first, "WITH") ? SqlQueryKind.Select
        : Is(first, "INSERT") ? SqlQueryKind.Insert
        : Is(first, "UPDATE") ? SqlQueryKind.Update
        : Is(first, "DELETE") ? SqlQueryKind.Delete
        : SqlQueryKind.Other;

    private sealed class Reader(List<SqlToken> t)
    {
        private readonly int[] _depth = Depths(t);
        private readonly Dictionary<string, string> _aliases = Aliases(t);

        public SqlBlock Block(int start, SqlQueryKind kind)
        {
            var level = _depth[start];
            var end = start + 1;
            while (end < t.Count && _depth[end] >= level && !(end > start && Is(t[end], "SELECT") && _depth[end] == level))
                end++;

            var clauses = new List<int>();
            for (var i = start + 1; i < end; i++)
                if (_depth[i] == level && t[i].Kind == SqlTokenKind.Word && Clauses.Contains(t[i].Value))
                    clauses.Add(i);
            int ClauseEnd(int at) => clauses.FirstOrDefault(c => c > at, end);
            int? Find(string word) => clauses.FirstOrDefault(c => Is(t[c], word)) is var at and > 0 ? at : null;

            var tables = TablesIn(start, end, level);
            var conditions = new List<SqlCondition>();
            var where = Find("WHERE");
            if (where is { } w)
                ReadConditions(w + 1, ClauseEnd(w), negated: false, alternative: false, tables, conditions);

            var order = Find("ORDER") is { } o && o + 1 < end && Is(t[o + 1], "BY")
                ? OrderKeys(o + 2, ClauseEnd(o + 1), tables)
                : [];
            var from = Find("FROM");
            return new SqlBlock(
                kind,
                tables,
                [.. conditions],
                where is not null,
                order,
                Find("LIMIT") is { } l ? Operand(l + 1, ClauseEnd(l), tables) : null,
                Find("OFFSET") is { } f ? Operand(f + 1, ClauseEnd(f), tables) : null,
                from is { } fr ? Joins(fr + 1, ClauseEnd(fr), level, tables) : [],
                kind == SqlQueryKind.Select && from is { } at && CountOnly(start + 1, at));
        }

        private ImmutableArray<SqlCondition> Joins(int start, int end, int level, ImmutableArray<string> tables)
        {
            var joins = new List<SqlCondition>();
            for (var i = start; i < end; i++)
            {
                if (_depth[i] != level || !Is(t[i], "ON"))
                    continue;
                var stop = i + 1;
                while (stop < end && !(_depth[stop] == level && (t[stop].Value == "," || (t[stop].Kind == SqlTokenKind.Word && JoinWords.Contains(t[stop].Value)))))
                    stop++;
                var read = new List<SqlCondition>();
                ReadConditions(i + 1, stop, negated: false, alternative: false, tables, read);
                joins.AddRange(read.Select(c => c with { Clause = SqlClause.Join }));
                i = stop - 1;
            }
            return [.. joins];
        }

        private bool CountOnly(int start, int end)
        {
            var items = Parts(start, end, _depth[start], ",");
            return items.Count == 1 && items[0].End - items[0].Start >= 3 && Is(t[items[0].Start], "COUNT") && t[items[0].Start + 1].Value == "(";
        }

        // The tables this block reads or writes itself, not those of the blocks inside it.
        private ImmutableArray<string> TablesIn(int start, int end, int level)
        {
            var tables = new List<string>();
            for (var i = start; i < end - 1; i++)
                if (_depth[i] == level && (Is(t[i], "FROM") || Is(t[i], "JOIN") || (i == start && Is(t[i], "UPDATE"))) && IsName(t[i + 1]))
                    tables.Add(TableName(i + 1));
            return [.. tables.Distinct()];
        }

        private string TableName(int at) =>
            at + 2 < t.Count && t[at + 1].Value == "." && IsName(t[at + 2]) ? Name(t[at + 2]) : Name(t[at]);

        private static Dictionary<string, string> Aliases(List<SqlToken> t)
        {
            var aliases = new Dictionary<string, string>(StringComparer.Ordinal);
            for (var i = 0; i < t.Count - 1; i++)
            {
                if (!(Is(t[i], "FROM") || Is(t[i], "JOIN") || Is(t[i], "UPDATE") || Is(t[i], "INTO")) || !IsName(t[i + 1]))
                    continue;
                var at = i + 1;
                var table = Name(t[at]);
                if (at + 2 < t.Count && t[at + 1].Value == "." && IsName(t[at + 2]))
                {
                    at += 2;
                    table = Name(t[at]);
                }
                at++;
                if (at < t.Count && Is(t[at], "AS"))
                    at++;
                if (at < t.Count && IsName(t[at]) && !(t[at].Kind == SqlTokenKind.Word && NotAliases.Contains(t[at].Value)))
                    aliases[Name(t[at])] = table;
                aliases.TryAdd(table, table);
            }
            return aliases;
        }

        private void ReadConditions(int start, int end, bool negated, bool alternative, ImmutableArray<string> tables, List<SqlCondition> into)
        {
            if (start >= end)
                return;
            var level = _depth[start];
            var ors = Parts(start, end, level, "OR");
            foreach (var (s, e) in ors)
                foreach (var (s2, e2) in Parts(s, e, level, "AND"))
                    Atom(s2, e2, negated, alternative || ors.Count > 1, tables, into);
        }

        private void Atom(int start, int end, bool negated, bool alternative, ImmutableArray<string> tables, List<SqlCondition> into)
        {
            if (start >= end)
                return;
            if (Is(t[start], "NOT"))
            {
                Atom(start + 1, end, !negated, alternative, tables, into);
                return;
            }
            if (t[start].Value == "(" && Closing(start) == end - 1 && !Is(t[start + 1], "SELECT"))
            {
                ReadConditions(start + 1, end - 1, negated, alternative, tables, into);
                return;
            }
            // EF Core keeps NOT IN true for a NULL in the subquery: NOT (COALESCE(x IN (SELECT …), FALSE)).
            if (Is(t[start], "COALESCE") && start + 1 < end && t[start + 1].Value == "(" && Closing(start + 1) == end - 1)
            {
                var first = Parts(start + 2, end - 1, _depth[start + 2], ",")[0];
                Atom(first.Start, first.End, negated, alternative, tables, into);
                return;
            }
            if (Comparison(start, end, negated, alternative, tables) is { } condition)
                into.Add(condition);
        }

        private SqlCondition? Comparison(int start, int end, bool negated, bool alternative, ImmutableArray<string> tables)
        {
            var level = _depth[start];
            for (var op = start + 1; op < end; op++)
            {
                if (_depth[op] != level || OperatorAt(op, end) is not { } found)
                    continue;
                if (Left(start, op, tables) is not { } left)
                    return null;
                var (name, next) = found;
                var (column, wrapper, expression) = left;
                if (name is "=" or "<>" && next < end && (Is(t[next], "ANY") || Is(t[next], "ALL")) && next + 1 < end && t[next + 1].Value == "(")
                {
                    var inner = Operand(next + 2, Closing(next + 1), tables);
                    var array = inner.Kind == OperandKind.Parameter ? inner with { Kind = OperandKind.Array } : inner;
                    return new SqlCondition(column, wrapper, expression, $"{name} {t[next].Value.ToUpperInvariant()}", array, negated, alternative);
                }
                var value = name is "IS NULL" or "IS NOT NULL" ? new SqlOperand(OperandKind.Null) : Operand(next, end, tables);
                return name.StartsWith("NOT ", StringComparison.Ordinal)
                    ? new SqlCondition(column, wrapper, expression, name[4..], value, !negated, alternative)
                    : new SqlCondition(column, wrapper, expression, name, value, negated, alternative);
            }
            return null;
        }

        private (string Name, int Next)? OperatorAt(int at, int end)
        {
            var token = t[at];
            if (token.Kind == SqlTokenKind.Symbol && token.Value is "=" or "<" or ">" or "!")
            {
                var symbol = token.Value;
                var next = at + 1;
                if (next < end && t[next].Kind == SqlTokenKind.Symbol && t[next].Value is "=" or ">")
                    symbol += t[next++].Value;
                return symbol == "!" ? null : (symbol, next);
            }
            if (token.Kind != SqlTokenKind.Word)
                return null;
            var word = token.Value.ToUpperInvariant();
            if (word is "LIKE" or "ILIKE" or "IN" or "BETWEEN")
                return (word, at + 1);
            if (word == "NOT" && at + 1 < end && t[at + 1].Kind == SqlTokenKind.Word && t[at + 1].Value.ToUpperInvariant() is "LIKE" or "ILIKE" or "IN")
                return ("NOT " + t[at + 1].Value.ToUpperInvariant(), at + 2);
            if (word == "IS" && at + 1 < end && Is(t[at + 1], "NULL"))
                return ("IS NULL", at + 2);
            if (word == "IS" && at + 2 < end && Is(t[at + 1], "NOT") && Is(t[at + 2], "NULL"))
                return ("IS NOT NULL", at + 3);
            return null;
        }

        private (SqlColumn Column, string? Wrapper, string Expression)? Left(int start, int end, ImmutableArray<string> tables)
        {
            string? cast = null;
            var expression = Text(start, end);
            if (end - start >= 3 && t[end - 3].Value == ":" && t[end - 2].Value == ":" && IsName(t[end - 1]))
            {
                cast = "::" + t[end - 1].Value.ToLowerInvariant();
                end -= 3;
            }
            if (Column(start, end, tables) is { } plain)
                return (plain, cast, expression);
            if (end - start >= 3 && IsName(t[start]) && t[start + 1].Value == "(" && Closing(start + 1) == end - 1)
            {
                for (var i = start + 2; i < end - 1; i++)
                    if ((Column(i, Math.Min(i + 3, end - 1), tables) ?? Column(i, i + 1, tables)) is { } inside)
                        return (inside, t[start].Value.ToLowerInvariant(), expression);
            }
            return null;
        }

        // alias."Column" or a bare "Column"; a quoted name is always a column, a bare word only when qualified.
        private SqlColumn? Column(int start, int end, ImmutableArray<string> tables)
        {
            if (end - start == 3 && IsName(t[start]) && t[start + 1].Value == "." && IsName(t[start + 2]))
                return new SqlColumn(_aliases.GetValueOrDefault(Name(t[start])), Name(t[start + 2]));
            if (end - start >= 1 && t[start].Kind == SqlTokenKind.QuotedIdentifier && (end - start == 1 || t[start + 1].Value != "."))
                return end - start == 1 ? new SqlColumn(tables.Length == 1 ? tables[0] : null, Name(t[start])) : null;
            return null;
        }

        private SqlOperand Operand(int start, int end, ImmutableArray<string> tables)
        {
            if (start >= end)
                return new SqlOperand(OperandKind.Other);
            var first = t[start];
            switch (first.Kind)
            {
                case SqlTokenKind.Parameter:
                    return new SqlOperand(OperandKind.Parameter, first.Value.TrimStart('@', ':', '$'));
                case SqlTokenKind.Text:
                    return new SqlOperand(OperandKind.Text, first.Value);
                case SqlTokenKind.Number:
                    return new SqlOperand(OperandKind.Number, first.Value);
            }
            if (Is(first, "NULL"))
                return new SqlOperand(OperandKind.Null);
            if (first.Value == "(")
            {
                var close = Closing(start);
                if (start + 1 < close && Is(t[start + 1], "SELECT"))
                {
                    var selected = SelectedColumn(start + 1, close);
                    return new SqlOperand(OperandKind.Subquery, Selected: selected);
                }
                var items = Parts(start + 1, close, _depth[start + 1 < close ? start + 1 : start], ",");
                return new SqlOperand(OperandKind.List, Count: items.Count, HasNull: items.Any(p => p.End - p.Start == 1 && Is(t[p.Start], "NULL")));
            }
            var columnEnd = start + (start + 2 < end && t[start + 1].Value == "." ? 3 : 1);
            return Column(start, columnEnd, tables) is { } column
                ? new SqlOperand(OperandKind.Column, Selected: column)
                : new SqlOperand(OperandKind.Other, Text(start, end));
        }

        private SqlColumn? SelectedColumn(int select, int close)
        {
            var from = Enumerable.Range(select, close - select).FirstOrDefault(i => _depth[i] == _depth[select] && Is(t[i], "FROM"));
            if (from == 0 || from - select != 4 || from + 1 >= close || !IsName(t[from + 1]))
                return null;
            var column = Column(select + 1, from, [TableName(from + 1)]);
            return column is null ? null : column with { Table = column.Table ?? TableName(from + 1) };
        }

        private ImmutableArray<SqlOrderKey> OrderKeys(int start, int end, ImmutableArray<string> tables) =>
        [
            .. Parts(start, end, _depth[start], ",").Select(part =>
            {
                var last = part.End;
                if (last - 2 > part.Start && Is(t[last - 2], "NULLS"))
                    last -= 2;
                var descending = last - 1 > part.Start && Is(t[last - 1], "DESC");
                if (last - 1 > part.Start && (Is(t[last - 1], "ASC") || descending))
                    last--;
                return new SqlOrderKey(Column(part.Start, last, tables), Text(part.Start, last), descending);
            }),
        ];

        // Split at a word or comma at this level; the AND of a BETWEEN stays inside its condition.
        private List<(int Start, int End)> Parts(int start, int end, int level, string separator)
        {
            var parts = new List<(int, int)>();
            var from = start;
            var between = false;
            for (var i = start; i < end; i++)
            {
                if (_depth[i] != level)
                    continue;
                if (Is(t[i], "BETWEEN"))
                    between = true;
                var splits = separator == "," ? t[i].Value == "," : Is(t[i], separator);
                if (splits && separator == "AND" && between)
                {
                    between = false;
                    continue;
                }
                if (splits)
                {
                    parts.Add((from, i));
                    from = i + 1;
                }
            }
            parts.Add((from, end));
            return parts;
        }

        private int Closing(int open)
        {
            for (var i = open + 1; i < t.Count; i++)
                if (t[i].Value == ")" && _depth[i] == _depth[open])
                    return i;
            return t.Count;
        }

        // The tokens as written, without the table aliases: an index is declared on the table's own columns.
        private string Text(int start, int end)
        {
            var text = new System.Text.StringBuilder();
            string? previous = null;
            for (var i = start; i < end; i++)
            {
                if (IsName(t[i]) && i + 2 < end && t[i + 1].Value == "." && IsName(t[i + 2]) && _aliases.ContainsKey(Name(t[i])))
                    i += 2;
                var token = t[i].Value;
                var call = token == "(" && i > start && IsName(t[i - 1]);
                if (previous is not (null or "(" or "." or ":") && token is not (")" or "," or "." or ":") && !call)
                    text.Append(' ');
                text.Append(token);
                previous = token;
            }
            return text.ToString();
        }
    }
}
