using System.Security.Cryptography;
using System.Text;

namespace EFQueryProfiler.Analysis;

internal static class SqlShape
{
    private static readonly HashSet<string> TransactionControl =
        new(["BEGIN", "START", "COMMIT", "END", "ROLLBACK", "ABORT", "SAVEPOINT", "RELEASE"], StringComparer.OrdinalIgnoreCase);

    public static string Normalize(string sql)
    {
        var parts = new List<string>();
        foreach (var token in SqlTokenizer.Tokenize(sql))
        {
            switch (token.Kind)
            {
                case SqlTokenKind.Text or SqlTokenKind.Number or SqlTokenKind.Parameter:
                    parts.Add("?");
                    break;
                case SqlTokenKind.Comment or SqlTokenKind.Whitespace:
                    if (parts is not [.., " "])
                        parts.Add(" ");
                    break;
                default:
                    parts.Add(token.Value);
                    break;
            }
        }
        return string.Concat(CollapseValueLists(parts)).Trim();
    }

    public static string Fingerprint(string sql) =>
        Convert.ToHexStringLower(SHA1.HashData(Encoding.UTF8.GetBytes(Normalize(sql))))[..12];

    public static bool IsTransactionControl(string sql) =>
        Significant(SqlTokenizer.Tokenize(sql)).FirstOrDefault() is { Kind: SqlTokenKind.Word } first
        && TransactionControl.Contains(first.Value);

    public static string? MainTable(string sql)
    {
        var tokens = Significant(SqlTokenizer.Tokenize(sql)).ToList();
        for (var i = 0; i + 1 < tokens.Count; i++)
        {
            if (tokens[i].Kind != SqlTokenKind.Word || tokens[i].Value.ToUpperInvariant() is not ("FROM" or "INTO" or "UPDATE"))
                continue;
            var name = i + 1;
            while (name + 2 < tokens.Count && tokens[name + 1].Value == "." && IsName(tokens[name + 2]))
                name += 2;
            return IsName(tokens[name]) ? tokens[name].Value.Trim('"') : null;
        }
        return null;
    }

    private static bool IsName(SqlToken token) => token.Kind is SqlTokenKind.Word or SqlTokenKind.QuotedIdentifier;

    private static IEnumerable<SqlToken> Significant(IEnumerable<SqlToken> tokens) =>
        tokens.Where(t => t.Kind is not (SqlTokenKind.Whitespace or SqlTokenKind.Comment));

    // "( ?, ?, ? )" becomes "(?)": IN lists of any length share one shape.
    private static List<string> CollapseValueLists(List<string> parts)
    {
        var result = new List<string>(parts.Count);
        for (var i = 0; i < parts.Count; i++)
        {
            if (parts[i] == "(" && EndOfValueList(parts, i + 1) is { } end)
            {
                result.Add("(?)");
                i = end;
            }
            else
                result.Add(parts[i]);
        }
        return result;
    }

    private static int? EndOfValueList(List<string> parts, int i)
    {
        var expectValue = true;
        for (; i < parts.Count; i++)
        {
            switch (parts[i])
            {
                case " ":
                    continue;
                case "?" when expectValue:
                case "," when !expectValue:
                    expectValue = !expectValue;
                    continue;
                case ")" when !expectValue:
                    return i;
                default:
                    return null;
            }
        }
        return null;
    }
}
