using System.Collections.Immutable;
using EFQueryProfiler.Analysis;
using EFQueryProfiler.Storage;

namespace EFQueryProfiler.Tests.Analysis;

public sealed class ExplainStatementTests
{
    private static readonly Version Postgres18 = new(18, 6);

    [Fact]
    public void Whole_values_are_written_into_the_sql_as_literals()
    {
        var request = Request(
            """SELECT u."Id" FROM "Users" AS u WHERE u."Name" = @name AND u."Id" = ANY (@ids) AND u."Score" > @min LIMIT @p;""",
            ("name", "O'Brien"), ("ids", ImmutableArray.Create<object?>(1L, 2L)), ("min", -5L), ("p", 10L));

        Assert.Equal(
            """SELECT u."Id" FROM "Users" AS u WHERE u."Name" = 'O''Brien' AND u."Id" = ANY ('{1,2}') AND u."Score" > (-5) LIMIT 10""",
            request.Sql);
        Assert.Equal((false, false, 0), (request.Generic, request.Approximate, request.Unbound));
    }

    [Theory]
    [InlineData(null, "NULL")]
    [InlineData(true, "TRUE")]
    [InlineData(2.5, "2.5")]
    [InlineData("2024-05-01T10:20:30.1234567Z", "'2024-05-01T10:20:30.1234567Z'")]
    public void A_literal_is_what_postgres_reads_back_as_the_value(object? value, string literal) =>
        Assert.Equal(literal, ExplainStatement.Literal(value));

    [Fact]
    public void An_array_quotes_its_text_and_leaves_null_bare() =>
        Assert.Equal("""'{"a\"b","c\\d",NULL,"it''s"}'""", ExplainStatement.Literal(ImmutableArray.Create<object?>("a\"b", "c\\d", null, "it's")));

    [Fact]
    public void Hidden_values_make_a_generic_plan_numbered_by_first_use()
    {
        var request = Request("""SELECT u."Id" FROM "Users" AS u WHERE u."Name" = @text OR (u."Name" IS NULL AND @text IS NULL) LIMIT @p""");

        Assert.Equal("""SELECT u."Id" FROM "Users" AS u WHERE u."Name" = $1 OR (u."Name" IS NULL AND $1 IS NULL) LIMIT $2""", request.Sql);
        Assert.Equal((true, false, 2), (request.Generic, request.Approximate, request.Unbound));
    }

    [Fact]
    public void Text_the_privacy_mode_replaced_makes_the_plan_approximate() =>
        Assert.True(Request("""SELECT u."Id" FROM "Users" AS u WHERE u."Name" = '?' AND u."Id" = @id""").Approximate);

    [Theory]
    [InlineData("[redacted]")]
    [InlineData("<12 bytes>")]
    [InlineData("<NpgsqlRange`1>")]
    public void A_value_kept_only_as_a_mark_makes_the_plan_generic(string mark) =>
        Assert.True(Request("""SELECT u."Id" FROM "Users" AS u WHERE u."Name" = @name""", ("name", mark)).Generic);

    [Fact]
    public void A_list_cut_at_capture_makes_the_plan_generic()
    {
        var query = Query("""SELECT u."Id" FROM "Users" AS u WHERE u."Id" = ANY (@ids)""", ("ids", ImmutableArray.CreateRange<object?>(Enumerable.Range(0, 100).Select(n => (object?)(long)n))))
            with { ListSizes = ImmutableDictionary<string, int>.Empty.Add("ids", 250) };

        Assert.True(ExplainStatement.Build(query, Postgres18).Request!.Generic);
    }

    [Fact]
    public void Before_postgres_12_hidden_values_leave_no_plan_and_cut_ones_an_approximate_one()
    {
        var sql = """SELECT u."Id" FROM "Users" AS u WHERE u."Name" = @name""";

        Assert.Contains("PostgreSQL 11 cannot plan without them", ExplainStatement.Build(Query(sql), new Version(11, 0)).NoPlan!.Message);
        var approximate = ExplainStatement.Build(Query(sql, ("name", "[redacted]")), new Version(11, 0)).Request!;
        Assert.Equal((false, true), (approximate.Generic, approximate.Approximate));
    }

    [Fact]
    public void A_statement_without_parameters_is_asked_as_it_is()
    {
        var request = Request("""SELECT count(*)::int FROM "Users" AS u""");

        Assert.Equal(("""SELECT count(*)::int FROM "Users" AS u""", false), (request.Sql, request.Generic));
    }

    [Theory]
    [InlineData("SELECT 1…", "Only part of its SQL")]
    [InlineData("[not shown]", "Only part of its SQL")]
    [InlineData("""INSERT INTO "Tags" ("Label") VALUES (@p0);\nINSERT INTO "Tags" ("Label") VALUES (@p1);""", "sends 2 statements together")]
    [InlineData("SET statement_timeout = 0", "Only reads and writes have a plan")]
    [InlineData("-- a comment\nBEGIN", "Only reads and writes have a plan")]
    public void Some_commands_have_no_plan_and_say_why(string sql, string reason) =>
        Assert.Contains(reason, ExplainStatement.Build(Query(sql), Postgres18).NoPlan!.Message);

    [Theory]
    [InlineData("/* tagged */ SELECT 1")]
    [InlineData("(SELECT 1) UNION (SELECT 2)")]
    [InlineData("WITH x AS (SELECT 1) SELECT * FROM x")]
    [InlineData("""UPDATE "Users" SET "Name" = @p0 WHERE "Id" = @p1;""")]
    public void Reads_and_writes_after_comments_or_brackets_are_explainable(string sql) =>
        Assert.NotNull(ExplainStatement.Build(Query(sql), Postgres18).Request);

    private static ExplainRequest Request(string sql, params (string Name, object? Value)[] values) =>
        ExplainStatement.Build(Query(sql, values), Postgres18).Request!;

    private static QueryRecord Query(string sql, params (string Name, object? Value)[] values) => new()
    {
        Id = "q_1",
        Sql = sql,
        Fingerprint = "f",
        StartMs = 0,
        Outcome = QueryOutcome.Completed,
        ValuesShown = values.Length > 0,
        ParamNames = [.. values.Select(v => "@" + v.Name)],
        Params = [.. values.Select(v => v.Value)],
    };
}
