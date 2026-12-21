using System.Collections;
using System.Text.Json;
using System.Text.Json.Nodes;
using EFQueryProfiler.Capture;
using EFQueryProfiler.Privacy;

namespace EFQueryProfiler.Tests.Privacy;

public sealed class SqlPrivacyTests
{
    [Theory]
    [InlineData("-- user ada@example.com\nSELECT 1", "SELECT 1")]
    [InlineData("SELECT 1 /* ada */ WHERE name = 'O''Brien'", "SELECT 1  WHERE name = '?'")]
    [InlineData("SELECT '-- not a comment' AS a, \"Id\"", "SELECT '?' AS a, \"Id\"")]
    public void Text_literals_and_comments_are_hidden(string sql, string shown) =>
        Assert.Equal(shown, SqlPrivacy.HideTextAndComments(sql));

    [Fact]
    public void Values_bound_to_secret_looking_columns_or_names_are_redacted()
    {
        const string sql = """
            INSERT INTO "Users" ("Name", "PasswordHash") VALUES (@p0, @p1);
            UPDATE "Users" SET "ApiKey" = @p2 WHERE "Id" = @p3;
            """;
        CommandParameter[] parameters = [new("@p0", "Ada"), new("@p1", "hash"), new("@p2", "key"), new("@p3", 7), new("@token", "t")];

        var values = SqlPrivacy.ShowValues(sql, parameters);

        Assert.Equal(["Ada", SqlPrivacy.Redacted, SqlPrivacy.Redacted, 7L, SqlPrivacy.Redacted], values);
    }

    [Fact]
    public void Values_are_reduced_to_plain_json()
    {
        object?[] values = [DBNull.Value, 3, 2.5f, new string('x', 3_000), new byte[16], new DateOnly(2026, 12, 21), new[] { 1, 2 }, new Uri("http://x")];

        var json = JsonSerializer.Serialize(values.Select(v => ParameterValue.Sanitize(v)).ToArray());

        var expected = $$"""[null,3,2.5,"{{new string('x', 2_048)}}…","<16 bytes>","2026-12-21",[1,2],"<Uri>"]""";
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(expected), JsonNode.Parse(json)), json);
    }

    [Fact]
    public void The_duplicate_key_tells_equal_values_from_different_ones_and_skips_unknown_types()
    {
        const string sql = "SELECT 1 WHERE a = @a";

        var first = DuplicateKey.Compute(sql, [new("@a", "ab")]);

        Assert.Equal(first, DuplicateKey.Compute(sql, [new("@a", "ab")]));
        Assert.NotEqual(first, DuplicateKey.Compute(sql, [new("@a", "ac")]));
        Assert.NotEqual(first, DuplicateKey.Compute(sql, [new("@a", 1)]));
        Assert.Null(DuplicateKey.Compute(sql, [new("@a", new Uri("http://x"))]));
    }

    [Fact]
    public void Long_sql_is_cut_but_keeps_the_fingerprint_of_the_whole_statement()
    {
        const string sql = "SELECT u.\"Id\" FROM \"Users\" AS u WHERE u.\"Id\" = @id";

        var text = CommandText.Capture(sql, sql, [], showValues: false, maxSqlLength: 20);

        Assert.Equal(sql[..20] + "…", text.Sql);
        Assert.Equal(EFQueryProfiler.Analysis.SqlShape.Fingerprint(sql), text.Fingerprint);
    }

    [Fact]
    public void When_sanitizing_fails_only_the_metadata_is_kept()
    {
        const string sql = "SELECT 'secret' WHERE a = @a";

        var text = CommandText.Capture(sql, sql, [new("@a", new ThrowingList())], showValues: true, maxSqlLength: 100);

        Assert.Same(CommandText.Unavailable, text);
    }

    private sealed class ThrowingList : IEnumerable
    {
        public IEnumerator GetEnumerator() => throw new InvalidOperationException("secret");
    }
}
