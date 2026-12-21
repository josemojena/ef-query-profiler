namespace EFQueryProfiler.Analysis;

internal enum SqlTokenKind
{
    Word,
    QuotedIdentifier,
    Text,
    Number,
    Parameter,
    Comment,
    Whitespace,
    Symbol,
}

internal readonly record struct SqlToken(SqlTokenKind Kind, string Value);

// PostgreSQL's lexical rules, just enough to tell values from names, comments and parameters.
internal static class SqlTokenizer
{
    public static List<SqlToken> Tokenize(string sql)
    {
        var tokens = new List<SqlToken>();
        var i = 0;
        while (i < sql.Length)
        {
            var start = i;
            var kind = Scan(sql, ref i);
            tokens.Add(new SqlToken(kind, sql[start..i]));
        }
        return tokens;
    }

    private static SqlTokenKind Scan(string sql, ref int i)
    {
        var c = sql[i];
        var next = i + 1 < sql.Length ? sql[i + 1] : '\0';

        if (char.IsWhiteSpace(c))
        {
            i = Skip(sql, i, char.IsWhiteSpace);
            return SqlTokenKind.Whitespace;
        }
        if (c == '-' && next == '-')
        {
            i = sql.IndexOf('\n', i) is var end and >= 0 ? end : sql.Length;
            return SqlTokenKind.Comment;
        }
        if (c == '/' && next == '*')
        {
            i = EndOfBlockComment(sql, i);
            return SqlTokenKind.Comment;
        }
        if (c == '\'')
        {
            i = EndOfString(sql, i + 1, backslashEscapes: false);
            return SqlTokenKind.Text;
        }
        if (c is 'E' or 'e' && next == '\'')
        {
            i = EndOfString(sql, i + 2, backslashEscapes: true);
            return SqlTokenKind.Text;
        }
        if (c == '"')
        {
            i = EndOfQuoted(sql, i + 1);
            return SqlTokenKind.QuotedIdentifier;
        }
        if (c == '$' && char.IsAsciiDigit(next))
        {
            i = Skip(sql, i + 1, char.IsAsciiDigit);
            return SqlTokenKind.Parameter;
        }
        if (c == '$' && DollarTag(sql, i) is { } tag)
        {
            i = sql.IndexOf(tag, i + tag.Length, StringComparison.Ordinal) is var end and >= 0 ? end + tag.Length : sql.Length;
            return SqlTokenKind.Text;
        }
        if (c == '@' && IsWordStart(next))
        {
            i = Skip(sql, i + 1, IsWordPart);
            return SqlTokenKind.Parameter;
        }
        if (char.IsAsciiDigit(c) || (c == '.' && char.IsAsciiDigit(next)))
        {
            i = EndOfNumber(sql, i);
            return SqlTokenKind.Number;
        }
        if (IsWordStart(c))
        {
            i = Skip(sql, i, IsWordPart);
            return SqlTokenKind.Word;
        }
        i++;
        return SqlTokenKind.Symbol;
    }

    private static bool IsWordStart(char c) => char.IsLetter(c) || c == '_';

    private static bool IsWordPart(char c) => char.IsLetterOrDigit(c) || c is '_' or '$';

    private static int Skip(string sql, int i, Func<char, bool> part)
    {
        while (i < sql.Length && part(sql[i]))
            i++;
        return i;
    }

    private static int EndOfString(string sql, int i, bool backslashEscapes)
    {
        while (i < sql.Length)
        {
            if (backslashEscapes && sql[i] == '\\')
                i += 2;
            else if (sql[i] == '\'' && i + 1 < sql.Length && sql[i + 1] == '\'')
                i += 2;
            else if (sql[i] == '\'')
                return i + 1;
            else
                i++;
        }
        return sql.Length;
    }

    private static int EndOfQuoted(string sql, int i)
    {
        while (i < sql.Length)
        {
            if (sql[i] == '"' && i + 1 < sql.Length && sql[i + 1] == '"')
                i += 2;
            else if (sql[i] == '"')
                return i + 1;
            else
                i++;
        }
        return sql.Length;
    }

    // PostgreSQL lets block comments nest.
    private static int EndOfBlockComment(string sql, int i)
    {
        var depth = 0;
        while (i < sql.Length)
        {
            if (sql[i] == '/' && i + 1 < sql.Length && sql[i + 1] == '*')
            {
                depth++;
                i += 2;
            }
            else if (sql[i] == '*' && i + 1 < sql.Length && sql[i + 1] == '/')
            {
                i += 2;
                if (--depth == 0)
                    return i;
            }
            else
                i++;
        }
        return sql.Length;
    }

    private static string? DollarTag(string sql, int i)
    {
        var end = Skip(sql, i + 1, c => char.IsLetterOrDigit(c) || c == '_');
        var valid = end < sql.Length && sql[end] == '$' && (end == i + 1 || IsWordStart(sql[i + 1]));
        return valid ? sql[i..(end + 1)] : null;
    }

    private static int EndOfNumber(string sql, int i)
    {
        i = Skip(sql, i, c => char.IsAsciiDigit(c) || c == '.');
        if (i < sql.Length && sql[i] is 'e' or 'E')
        {
            var exponent = i + 1 < sql.Length && sql[i + 1] is '+' or '-' ? i + 2 : i + 1;
            if (exponent < sql.Length && char.IsAsciiDigit(sql[exponent]))
                i = Skip(sql, exponent, char.IsAsciiDigit);
        }
        return i;
    }
}
