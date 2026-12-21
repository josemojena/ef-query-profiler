using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

namespace EFQueryProfiler.Storage;

internal static partial class SqlShape
{
    public static string Normalize(string sql)
    {
        sql = BlockComment.Replace(sql, " ");
        sql = LineComment.Replace(sql, " ");
        sql = StringLiteral.Replace(sql, "?");
        sql = Parameter.Replace(sql, "?");
        sql = Number.Replace(sql, "?");
        sql = ValueList.Replace(sql, "(?)");
        return Whitespace.Replace(sql, " ").Trim();
    }

    public static string Fingerprint(string sql) =>
        Convert.ToHexStringLower(SHA1.HashData(Encoding.UTF8.GetBytes(Normalize(sql))))[..12];

    [GeneratedRegex(@"/\*.*?\*/", RegexOptions.Singleline)]
    private static partial Regex BlockComment { get; }

    [GeneratedRegex("--[^\n]*")]
    private static partial Regex LineComment { get; }

    [GeneratedRegex("'(?:[^']|'')*'")]
    private static partial Regex StringLiteral { get; }

    [GeneratedRegex(@"[@$:]\w+")]
    private static partial Regex Parameter { get; }

    [GeneratedRegex(@"\b\d+(?:\.\d+)?\b")]
    private static partial Regex Number { get; }

    [GeneratedRegex(@"\(\s*\?(?:\s*,\s*\?)*\s*\)")]
    private static partial Regex ValueList { get; }

    [GeneratedRegex(@"\s+")]
    private static partial Regex Whitespace { get; }
}
