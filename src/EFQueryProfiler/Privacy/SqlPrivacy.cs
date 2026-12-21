using System.Collections.Immutable;
using System.Text.RegularExpressions;
using EFQueryProfiler.Analysis;

namespace EFQueryProfiler.Privacy;

internal readonly record struct CommandParameter(string Name, object? Value);

internal static partial class SqlPrivacy
{
    public const string Redacted = "[redacted]";

    public static string HideTextAndComments(string sql) =>
        string.Concat(SqlTokenizer.Tokenize(sql).Select(token => token.Kind switch
        {
            SqlTokenKind.Text => "'?'",
            SqlTokenKind.Comment => "",
            _ => token.Value,
        })).Trim();

    public static ImmutableArray<object?> ShowValues(string sql, IReadOnlyList<CommandParameter> parameters)
    {
        var secret = SecretParameters(sql);
        return [.. parameters.Select(p =>
            secret.Contains(Bare(p.Name)) || Secret.IsMatch(p.Name) ? Redacted : ParameterValue.Sanitize(p.Value))];
    }

    private static HashSet<string> SecretParameters(string sql)
    {
        var names = new HashSet<string>();
        foreach (Match match in Compared.Matches(sql))
            if (Secret.IsMatch(match.Groups["column"].Value))
                names.Add(match.Groups["parameter"].Value);

        if (Insert.Match(sql) is { Success: true } insert)
        {
            var columns = insert.Groups["columns"].Value.Split(',').Select(c => c.Trim().Trim('"')).ToArray();
            foreach (Match tuple in Tuple.Matches(sql, insert.Index + insert.Length))
            {
                var values = tuple.Groups["values"].Value.Split(',');
                for (var i = 0; i < values.Length && i < columns.Length; i++)
                    if (Secret.IsMatch(columns[i]) && SingleParameter.Match(values[i]) is { Success: true } parameter)
                        names.Add(parameter.Groups["parameter"].Value);
            }
        }
        return names;
    }

    private static string Bare(string name) => name.TrimStart('@', ':', '$');

    [GeneratedRegex("pass(word)?|secret|token|api[-_]?key|authorization|cookie", RegexOptions.IgnoreCase)]
    private static partial Regex Secret { get; }

    [GeneratedRegex(@"""?(?<column>[A-Za-z_]\w*)""?\s*=\s*[@:$](?<parameter>\w+)")]
    private static partial Regex Compared { get; }

    [GeneratedRegex(@"\binsert\s+into\s+[^(]+\((?<columns>[^)]*)\)\s*values\s*", RegexOptions.IgnoreCase)]
    private static partial Regex Insert { get; }

    [GeneratedRegex(@"\((?<values>[^()]*)\)")]
    private static partial Regex Tuple { get; }

    [GeneratedRegex(@"^\s*[@:$](?<parameter>\w+)\s*$")]
    private static partial Regex SingleParameter { get; }
}
