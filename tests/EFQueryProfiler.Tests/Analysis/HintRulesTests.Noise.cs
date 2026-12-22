using System.Collections.Immutable;
using System.Text.RegularExpressions;
using EFQueryProfiler.Analysis;

namespace EFQueryProfiler.Tests.Analysis;

// The same statements with SQL words where they are not SQL: comments, quoted aliases and text.
// Each must give exactly the findings it gave before, no more and no fewer.
public sealed partial class HintRulesTests
{
    private const string Words = """WHERE "Note" = NULL OR "Name" LIKE '%x' ORDER BY random() LIMIT 1 OFFSET 5000 NOT IN (NULL)""";

    private static readonly string Quoted = $"'{Words.Replace("'", "''", StringComparison.Ordinal)}'";

    private sealed record Case(string Sql, (string Name, object? Value)[]? Values = null, int? Rows = 1, Dictionary<string, int>? Sizes = null);

    private static readonly Dictionary<string, Case> Cases = new()
    {
        ["deep-offset"] = new($"""{Items} ORDER BY i."Name" LIMIT 20 OFFSET 5000"""),
        ["paging-without-order"] = new($"{Items} LIMIT @p1 OFFSET @p"),
        ["leading-wildcard"] = new($"""{Items} WHERE i."Name" LIKE @text_contains"""),
        ["insensitive-match"] = new($"""{Items} WHERE i."Name" ILIKE @pattern"""),
        ["short-pattern"] = new($"""{Items} WHERE i."Name" LIKE @pattern""", [("pattern", "%ab%")]),
        ["function-on-column"] = new($"""{Items} WHERE date_part('year', i."CreatedAt" AT TIME ZONE 'UTC')::int = 2024"""),
        ["or-across-columns"] = new($"""{Items} WHERE i."Name" = @text OR i."Note" = @text"""),
        ["not-equal"] = new($"""{Items} WHERE i."Score" <> 3"""),
        ["equals-null"] = new($"""{Items} WHERE i."Note" = NULL"""),
        ["not-in-subquery"] = new($"""{Items} WHERE NOT (COALESCE(i."Id" IN (SELECT t."ItemId" FROM "Tags" AS t), FALSE))"""),
        ["not-in-null"] = new($"""{Items} WHERE i."Note" NOT IN ('a', NULL)"""),
        ["long-in-list"] = new($"""{Items} WHERE i."Id" IN ({string.Join(", ", Enumerable.Range(0, 250).Select(n => $"@p{n}"))})"""),
        ["huge-in-list"] = new($"""{Items} WHERE i."Id" = ANY (@ids)""", Sizes: new() { ["ids"] = 1500 }),
        ["random-order"] = new($"{Items} ORDER BY random() LIMIT @p"),
        ["many-rows"] = new(Items, Rows: 2500),
        ["multiplied-rows"] = new("""
            SELECT i."Id", t."Id", p."Id" FROM "Items" AS i
            LEFT JOIN "Tags" AS t ON i."Id" = t."ItemId"
            LEFT JOIN "Photo" AS p ON i."Id" = p."ItemId"
            ORDER BY i."Id", t."Id"
            """),
        ["write-every-row"] = new("""DELETE FROM "Tags" AS t"""),
        ["update-every-row"] = new("""UPDATE "Items" AS i SET "Score" = @p"""),
        ["by-key"] = new($"""{Items} WHERE i."Id" = @id"""),
        ["filtered-write"] = new("""DELETE FROM "Tags" AS t WHERE t."ItemId" = @id"""),
    };

    public static TheoryData<string, string> Noisy() =>
        new(Cases.Keys.SelectMany(name => Noise.Keys.Select(noise => (name, noise))));

    private static readonly Dictionary<string, Func<string, string>> Noise = new()
    {
        ["comments"] = sql =>
            $"-- {Words}\n" + Table().Replace(sql, match => $"{match.Value} /* {Words} */", 1) + $" -- {Words}",
        ["aliases"] = sql =>
            Alias("t", "limit", Alias("i", "order", sql)),
        ["text"] = sql => sql switch
        {
            _ when sql.StartsWith("SELECT ", StringComparison.Ordinal) => $"SELECT {Quoted} AS \"Label\", {sql[7..]}",
            _ when sql.Contains(" SET ", StringComparison.Ordinal) => sql.Replace(" SET ", $" SET \"Note\" = {Quoted}, ", StringComparison.Ordinal),
            _ => $"{sql} RETURNING {Quoted} AS \"Label\"",
        },
        ["all"] = AllNoise,
    };

    private static string AllNoise(string sql) => Noise["comments"](Noise["text"](Noise["aliases"](sql)));

    [Theory]
    [MemberData(nameof(Noisy))]
    public void Sql_words_outside_the_sql_change_no_finding(string name, string noise)
    {
        var (sql, values, rows, sizes) = Cases[name];
        var noisy = Noise[noise](sql);
        Assert.NotEqual(sql, noisy);

        Assert.Equal(Shown(sql), Shown(noisy));

        string[] Shown(string text) =>
        [
            .. Findings(text, values, values is not null, rows, sizes).Select(f => $"{f.Rule}: {f.Message} | {f.Fix?.Code} | {f.Fix?.Sql}"),
        ];
    }

    [Fact]
    public void The_noisy_cases_cover_every_rule_and_find_nothing_in_the_clean_ones()
    {
        var found = Cases.ToDictionary(c => c.Key, c => Findings(c.Value.Sql, c.Value.Values, c.Value.Values is not null, c.Value.Rows, c.Value.Sizes));

        Assert.Equal(HintRules.All.Select(r => r.Id).Order(), found.Values.SelectMany(f => f).Select(f => f.Rule).Distinct().Order());
        Assert.Empty(found["by-key"]);
        Assert.Empty(found["filtered-write"]);
    }

    private static string Alias(string alias, string keyword, string sql) =>
        Regex.Replace(Regex.Replace(sql, $@"(?<![\w""'@]){alias}\.", $"\"{keyword}\"."), $@" AS {alias}\b", $" AS \"{keyword}\"");

    [GeneratedRegex("""(FROM|UPDATE) "\w+"( AS \w+)?""")]
    private static partial Regex Table();
}
