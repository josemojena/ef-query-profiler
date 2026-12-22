using System.Collections.Immutable;
using System.Text.RegularExpressions;
using EFQueryProfiler.Analysis;
using EFQueryProfiler.Storage;
using Microsoft.EntityFrameworkCore;

namespace EFQueryProfiler.Tests.Analysis;

// The SQL is what EF Core 10 and Npgsql 10 send, as a probe printed it, unless a test says otherwise.
public sealed partial class HintRulesTests
{
    private const string Items = """SELECT i."Id", i."Name" FROM "Items" AS i""";

    [Fact]
    public void A_deep_offset_suggests_keyset_paging_by_the_same_order_and_the_key()
    {
        var finding = Single("deep-offset", Findings($"""{Items} ORDER BY i."Name" LIMIT @p1 OFFSET @p""", ("p1", 20), ("p", 5000)));

        Assert.Equal("Skips 5,000 rows to return the next ones: every page reads all the rows before it.", finding.Message);
        Assert.Equal("""
            db.Items
                .Where(i => string.Compare(i.Name, lastName) > 0 || (i.Name == lastName && i.Id > lastId))
                .OrderBy(i => i.Name).ThenBy(i => i.Id)
                .Take(pageSize)
            """, finding.Fix?.Code);
    }

    [Fact]
    public void A_descending_key_pages_backwards()
    {
        var finding = Single("deep-offset", Findings($"""{Items} ORDER BY i."Id" DESC LIMIT 20 OFFSET 3000"""));

        Assert.Equal("""
            db.Items
                .Where(i => i.Id < lastId)
                .OrderByDescending(i => i.Id)
                .Take(pageSize)
            """, finding.Fix?.Code);
    }

    [Fact]
    public void A_shallow_offset_is_fine_and_a_hidden_one_is_not_checked()
    {
        var sql = $"""{Items} ORDER BY i."Id" LIMIT @p1 OFFSET @p""";

        Assert.DoesNotContain(Findings(sql, ("p1", 20), ("p", 40)), f => f.Rule == "deep-offset");
        var hidden = Single("deep-offset", Findings(sql));
        Assert.True(hidden.Unchecked);
        Assert.Contains("EnableSensitiveDataLogging()", hidden.Message);
    }

    [Fact]
    public void Paging_without_order_asks_for_the_key()
    {
        var finding = Single("paging-without-order", Findings($"{Items} LIMIT @p1 OFFSET @p"));

        Assert.Equal("Skips rows with no ORDER BY: the rows come in no fixed order, so pages can repeat or miss rows.", finding.Message);
        Assert.Equal(".OrderBy(i => i.Id)", finding.Fix?.Code);
    }

    [Theory]
    [InlineData("""ORDER BY i."Name" LIMIT @p1 OFFSET @p""")]
    [InlineData("LIMIT 1")]
    [InlineData("LIMIT 20 OFFSET 0")]
    public void An_ordered_page_or_a_first_row_needs_no_order(string tail) =>
        Assert.DoesNotContain(Findings($"{Items} {tail}"), f => f.Rule == "paging-without-order");

    [Fact]
    public void An_order_rows_can_tie_on_asks_for_the_key_last()
    {
        var finding = Single("unstable-order", Findings($"""{Items} ORDER BY i."Name" LIMIT @p1 OFFSET @p"""));

        Assert.Equal("""Pages through "Items" ordered by "Name", which several rows can share: rows with the same values can land on either page, so pages can repeat or miss rows.""", finding.Message);
        Assert.Equal(".ThenBy(i => i.Id)", finding.Fix?.Code);
    }

    [Theory]
    [InlineData("""SELECT i."Id" FROM "Items" AS i ORDER BY i."Name", i."Id" LIMIT @p1 OFFSET @p""")]
    [InlineData("""SELECT i."Id" FROM "Items" AS i ORDER BY i."Slug" LIMIT @p1 OFFSET @p""")]
    [InlineData("""SELECT t."Id" FROM "Tags" AS t WHERE t."ItemId" = @id ORDER BY t."Label" LIMIT @p1 OFFSET @p""")]
    public void A_unique_order_or_one_completed_by_the_filter_is_stable(string sql) =>
        Assert.DoesNotContain(Findings(sql), f => f.Rule == "unstable-order");

    [Fact]
    public void A_unique_index_on_a_nullable_column_does_not_make_the_order_stable() =>
        Single("unstable-order", Findings($"""{Items} ORDER BY i."Code" LIMIT @p1 OFFSET @p"""));

    [Fact]
    public void Contains_is_a_leading_wildcard_even_with_values_hidden()
    {
        var finding = Single("leading-wildcard", Findings($"""{Items} WHERE i."Name" LIKE @text_contains"""));

        Assert.Equal("""LIKE with % first on "Name": a B-tree index only finds a fixed start, so every row is read.""", finding.Message);
        Assert.Equal(("Items", "Name"), (finding.Table, finding.Column));
        Assert.Equal("""
            modelBuilder.HasPostgresExtension("pg_trgm");
            modelBuilder.Entity<Item>()
                .HasIndex(i => i.Name, "IX_Items_Name_trgm")
                .HasMethod("gin")
                .HasOperators("gin_trgm_ops");
            """, finding.Fix?.Code);
        Assert.Equal("""
            CREATE EXTENSION IF NOT EXISTS pg_trgm;
            CREATE INDEX "IX_Items_Name_trgm" ON "Items" USING gin ("Name" gin_trgm_ops);
            """, finding.Fix?.Sql);
    }

    [Fact]
    public void A_pattern_is_read_from_its_value_or_its_literal_and_otherwise_not_checked()
    {
        var like = $"""{Items} WHERE i."Name" LIKE @pattern ESCAPE ''""";

        Single("leading-wildcard", Findings(like, ("pattern", "%abc")));
        Assert.DoesNotContain(Findings(like, ("pattern", "abc%")), f => f.Rule == "leading-wildcard");
        Assert.True(Single("leading-wildcard", Findings(like)).Unchecked);
        Assert.DoesNotContain(Findings($"""{Items} WHERE i."Name" LIKE @text_startswith"""), f => f.Rule == "leading-wildcard");
        Single("leading-wildcard", Findings($"""{Items} WHERE i."Name" LIKE '%abc'""", values: true));
        Assert.True(Single("leading-wildcard", Findings($"""{Items} WHERE i."Name" LIKE '?'""")).Unchecked);
    }

    [Fact]
    public void Postgres_rules_stay_quiet_on_other_databases()
    {
        var findings = Findings($"""{Items} WHERE i."Name" LIKE @text_contains AND NOT (COALESCE(i."Id" IN (SELECT t."ItemId" FROM "Tags" AS t), FALSE))""",
            provider: "Microsoft.EntityFrameworkCore.SqlServer");

        Assert.DoesNotContain(findings, f => f.Rule is "leading-wildcard" or "not-in-subquery");
    }

    [Fact]
    public void A_select_from_no_table_has_no_rows_to_count() =>
        Assert.Empty(Findings("SELECT pg_sleep(0.2)", rows: null));

    [Fact]
    public void A_provider_the_profiler_does_not_know_still_gets_the_rules_for_every_engine()
    {
        var findings = Findings($"""{Items} WHERE i."Name" LIKE @text_contains ORDER BY random() LIMIT @p""", provider: "Some.Unknown.Provider");

        Single("random-order", findings);
        Assert.DoesNotContain(findings, f => f.Rule == "leading-wildcard");
    }

    [Theory]
    [InlineData("'abc%'")]
    [InlineData("'%abc%'")]
    [InlineData("@pattern")]
    public void Ilike_reads_every_row_whatever_its_pattern_starts_with(string pattern)
    {
        var finding = Single("insensitive-match", Findings($"""{Items} WHERE i."Name" ILIKE {pattern}""", values: true));

        Assert.StartsWith("""ILIKE on "Name", which EF.Functions.ILike sends:""", finding.Message);
        Assert.Equal("trigram", finding.Fix?.Kind);
        Assert.DoesNotContain(Findings($"""{Items} WHERE i."Name" ILIKE {pattern}""", values: true), f => f.Rule == "leading-wildcard");
    }

    [Fact]
    public void A_fixed_start_with_like_is_not_insensitive() =>
        Assert.Empty(Findings($"""{Items} WHERE i."Name" LIKE 'abc%'""", values: true));

    [Theory]
    [InlineData("LIKE", "%ab%")]
    [InlineData("LIKE", "%a_c%")]
    [InlineData("ILIKE", "ab")]
    public void A_pattern_without_three_characters_in_a_row_is_short(string op, string pattern)
    {
        var findings = Findings($"""{Items} WHERE i."Name" {op} @pattern""", ("pattern", pattern));

        Assert.Equal(["short-pattern"], findings.Select(f => f.Rule));
        Assert.Equal(Severity.Info, findings[0].Severity);
    }

    [Theory]
    [InlineData("""LIKE @pattern""", "%abc%")]
    [InlineData("""LIKE @pattern""", "%a\\%b%")]
    [InlineData("""LIKE @pattern""", "ab%")]
    [InlineData("""LIKE @text_contains""", null)]
    public void A_long_enough_fixed_or_hidden_pattern_is_not_short(string like, string? pattern)
    {
        var sql = $"""{Items} WHERE i."Name" {like}""";

        Assert.DoesNotContain(pattern is null ? Findings(sql) : Findings(sql, ("pattern", pattern)), f => f.Rule == "short-pattern");
    }

    [Fact]
    public void An_or_across_two_columns_asks_for_an_index_on_each()
    {
        var finding = Single("or-across-columns", Findings($"""{Items} WHERE i."Name" = @text OR i."Note" = @text"""));

        Assert.Equal("""OR between "Name" and "Note": an index on one column cannot find the rows of the other side.""", finding.Message);
    }

    [Theory]
    [InlineData("""i."Score" = 1 OR i."Score" = 2""")]
    [InlineData("""i."Note" = @text OR (i."Note" IS NULL AND @text IS NULL)""")]
    [InlineData("""i."Name" = @text AND i."Note" = @text""")]
    public void An_or_on_one_column_or_none_is_fine(string where) =>
        Assert.DoesNotContain(Findings($"{Items} WHERE {where}"), f => f.Rule == "or-across-columns");

    [Theory]
    [InlineData("""i."Score" <> 3""", "<>")]
    [InlineData("""NOT (i."Id" = ANY (@ids) AND i."Id" = ANY (@ids) IS NOT NULL)""", "NOT IN")]
    public void A_lone_negation_does_not_narrow_the_read(string where, string op)
    {
        var finding = Single("not-equal", Findings($"{Items} WHERE {where}"));

        Assert.Matches($"^\"(Score|Id)\" {op} …: a B-tree index finds rows by the values they have", finding.Message);
    }

    [Theory]
    [InlineData("""i."Score" <> 3 AND i."Name" = @text""")]
    [InlineData("""i."Score" <> 3 AND i."CreatedAt" >= @since""")]
    [InlineData("""NOT (COALESCE(i."Id" IN (SELECT t."ItemId" FROM "Tags" AS t), FALSE))""")]
    public void A_negation_beside_a_narrowing_condition_or_a_subquery_is_not_flagged(string where) =>
        Assert.DoesNotContain(Findings($"{Items} WHERE {where}"), f => f.Rule == "not-equal");

    [Theory]
    [InlineData("=", "IS NULL")]
    [InlineData("<>", "IS NOT NULL")]
    public void Equals_null_is_never_true(string op, string instead)
    {
        var finding = Single("equals-null", Findings($"""{Items} WHERE i."Note" {op} NULL"""));

        Assert.Equal(Severity.Problem, finding.Severity);
        Assert.Equal($"""Write "Note" {instead}.""", finding.Fix?.Text);
    }

    [Fact]
    public void Is_null_is_fine() =>
        Assert.Empty(Findings($"""{Items} WHERE i."Note" IS NULL OR i."Note" IS NOT NULL"""));

    [Fact]
    public void Random_order_with_a_limit_sorts_every_row()
    {
        var finding = Single("random-order", Findings($"{Items} ORDER BY random() LIMIT @p"));

        Assert.Equal(".Where(i => i.Id >= randomId).OrderBy(i => i.Id).Take(1)", finding.Fix?.Code);
    }

    [Fact]
    public void Random_order_of_every_row_reads_them_all_anyway() =>
        Assert.DoesNotContain(Findings($"{Items} ORDER BY random()"), f => f.Rule == "random-order");

    [Fact]
    public void An_in_subquery_is_fine() =>
        Assert.Empty(Findings($"""{Items} WHERE i."Id" IN (SELECT t."ItemId" FROM "Tags" AS t)"""));

    [Fact]
    public void A_function_on_a_column_suggests_an_index_on_the_same_expression()
    {
        var finding = Single("function-on-column", Findings($"""{Items} WHERE date_part('year', i."CreatedAt" AT TIME ZONE 'UTC')::int = 2024"""));

        Assert.Equal("""date_part() on "CreatedAt" hides the column from its index: compare the column itself, or index the same expression.""", finding.Message);
        Assert.Equal("""CREATE INDEX "IX_Items_CreatedAt_date_part" ON "Items" ((date_part('year', "CreatedAt" AT TIME ZONE 'UTC')::int));""", finding.Fix?.Sql);
        Assert.StartsWith("migrationBuilder.Sql(", finding.Fix?.Code);
    }

    [Theory]
    [InlineData("""i."Name" = @text""")]
    [InlineData("""i."Name"::text = @text""")]
    public void A_bare_column_or_a_harmless_cast_keeps_its_index(string where) =>
        Assert.DoesNotContain(Findings($"{Items} WHERE {where}"), f => f.Rule == "function-on-column");

    [Fact]
    public void Ef_cores_not_in_a_subquery_suggests_not_exists_through_any()
    {
        var finding = Single("not-in-subquery", Findings($"""{Items} WHERE NOT (COALESCE(i."Id" IN (SELECT t."ItemId" FROM "Tags" AS t), FALSE))"""));

        Assert.Equal(".Where(i => !db.Tags.Any(t => t.ItemId == i.Id))", finding.Fix?.Code);
    }

    [Fact]
    public void Not_in_with_a_null_is_a_problem_and_in_with_one_is_not()
    {
        var finding = Single("not-in-null", Findings($"""{Items} WHERE i."Note" NOT IN ('a', NULL)"""));

        Assert.Equal(Severity.Problem, finding.Severity);
        Assert.DoesNotContain(Findings($"""{Items} WHERE i."Note" IN ('a', NULL)"""), f => f.Rule == "not-in-null");
    }

    [Fact]
    public void A_long_written_list_is_noted_and_a_short_one_is_not()
    {
        static string In(int size) => $"""{Items} WHERE i."Id" IN ({string.Join(", ", Enumerable.Range(0, size).Select(n => $"@p{n}"))})""";

        Assert.Equal("""IN with 250 values on "Id": each value is its own lookup, and every new length is a new SQL text for the database to plan.""",
            Single("long-in-list", Findings(In(250))).Message);
        Assert.Empty(Findings(In(150)));
        Single("huge-in-list", Findings(In(1200)));
        Assert.DoesNotContain(Findings(In(1200)), f => f.Rule == "long-in-list");
    }

    [Fact]
    public void A_huge_array_is_noted_once_even_where_ef_core_writes_it_twice()
    {
        var sql = $"""{Items} WHERE NOT (i."Id" = ANY (@ids) AND i."Id" = ANY (@ids) IS NOT NULL)""";

        var finding = Single("huge-in-list", Findings(sql, sizes: new() { ["ids"] = 1500 }));
        Assert.StartsWith("""= ANY with an array of 1,500 values on "Id":""", finding.Message);
        Assert.DoesNotContain(Findings(sql, sizes: new() { ["ids"] = 300 }), f => f.Rule == "huge-in-list");
    }

    [Fact]
    public void Many_rows_without_a_limit_are_noted_and_unknown_rows_are_not_checked()
    {
        Assert.Equal("Returned 2,500 rows with no limit: if the page shows fewer, Take() or keyset paging reads only those.",
            Single("many-rows", Findings(Items, rows: 2500)).Message);
        Assert.Empty(Findings(Items, rows: 10));
        Assert.Empty(Findings($"{Items} LIMIT 5000", rows: 5000));
        Assert.True(Single("many-rows", Findings(Items, rows: null)).Unchecked);
    }

    [Theory]
    [InlineData("""DELETE FROM "Tags" AS t""", """Deletes every row of "Tags": an ExecuteDelete with no Where before it, or SQL without WHERE.""")]
    [InlineData("""UPDATE "Items" AS i SET "Score" = @p""", """Updates every row of "Items": an ExecuteUpdate with no Where before it, or SQL without WHERE.""")]
    public void A_write_without_where_changes_every_row(string sql, string message) =>
        Assert.Equal(message, Single("write-every-row", Findings(sql)).Message);

    [Theory]
    [InlineData("""DELETE FROM "Tags" AS t WHERE t."ItemId" = @id""")]
    [InlineData("""UPDATE "Items" SET "Score" = @p0 WHERE "Id" = @p1;""")]
    public void A_filtered_write_is_fine(string sql) => Assert.Empty(Findings(sql));

    [Fact]
    public void Sql_words_in_comments_text_and_aliases_raise_nothing()
    {
        var sql = """
            -- OFFSET 5000 ORDER BY NOT IN (NULL)
            SELECT "offset"."Id", 'DELETE FROM "Tags"' AS "Label"
            FROM "Items" AS "offset" /* LIKE '%x' */
            WHERE "offset"."Name" = 'NOT IN (1, NULL) LIKE ''%x'' OFFSET 9000'
            ORDER BY "offset"."Id"
            LIMIT 20
            """;

        Assert.Empty(Findings(sql, values: true, rows: 20));
    }

    [Fact]
    public void Cut_or_hidden_sql_raises_nothing()
    {
        Assert.Empty(HintAnalyzer.Findings(Profile(Query("DELETE FROM \"Tags\" AS t…"))));
        Assert.Empty(HintAnalyzer.Findings(Profile(Query("[not shown]"))));
        Assert.Single(HintAnalyzer.Findings(Profile(Query("DELETE FROM \"Tags\" AS t"))));
    }

    [Fact]
    public void A_rule_that_throws_does_not_stop_the_others()
    {
        var throws = new QueryRule("throws", "*", Severity.Info, Evidence.Sql, "x", "x", null, _ => throw new InvalidOperationException());
        var query = Query("DELETE FROM \"Tags\" AS t");

        var findings = HintAnalyzer.Of(query, SqlQuery.Parse(query.Sql), [throws, .. HintRules.All]);

        Assert.Equal(["write-every-row"], findings.Select(f => f.Rule));
    }

    [Fact]
    public void Every_rule_has_a_stable_id_where_it_applies_and_what_to_do()
    {
        Assert.Equal(HintRules.All.Length, HintRules.All.Select(r => r.Id).Distinct().Count());
        Assert.All(HintRules.All, rule =>
        {
            Assert.Matches(Kebab(), rule.Id);
            Assert.Matches(Applies(), rule.Applies);
            Assert.NotEmpty(rule.Explanation);
            Assert.NotEmpty(rule.Example);
        });
    }

    [GeneratedRegex("^[a-z]+(-[a-z]+)*$")]
    private static partial Regex Kebab();

    [GeneratedRegex(@"^(\*|[a-z]+(@<?\d+)?)$")]
    private static partial Regex Applies();

    private static Finding Single(string rule, ImmutableArray<Finding> findings) => Assert.Single(findings, f => f.Rule == rule);

    private static ImmutableArray<Finding> Findings(string sql, params (string Name, object? Value)[] values) =>
        Findings(sql, values, values.Length > 0);

    private static ImmutableArray<Finding> Findings(
        string sql,
        (string Name, object? Value)[]? parameters = null,
        bool values = false,
        int? rows = 1,
        Dictionary<string, int>? sizes = null,
        string provider = "Npgsql.EntityFrameworkCore.PostgreSQL")
    {
        var query = Query(sql) with
        {
            ParamNames = values ? [.. (parameters ?? []).Select(p => "@" + p.Name)] : [],
            Params = values ? [.. (parameters ?? []).Select(p => p.Value)] : [],
            ValuesShown = values,
            Rows = rows,
            ListSizes = (sizes ?? []).ToImmutableDictionary(),
            Provider = provider,
        };
        return HintAnalyzer.Of(query, SqlQuery.Parse(sql), HintRules.All);
    }

    private static readonly Microsoft.EntityFrameworkCore.Metadata.IModel Model = new ShopContext().Model;

    private static QueryRecord Query(string sql) => new()
    {
        Id = "q_1",
        Sql = sql,
        Fingerprint = "f",
        StartMs = 0,
        Outcome = QueryOutcome.Completed,
        Context = typeof(ShopContext),
        Model = Model,
        Provider = "Npgsql.EntityFrameworkCore.PostgreSQL",
        Rows = 1,
    };

    private static Profile Profile(QueryRecord query) => new()
    {
        Token = "a1b2c3",
        Kind = ProfileKind.Api,
        Request = new RequestInfo("GET", "/", null, null),
        Outcome = ProfileOutcome.Completed,
        StartedAt = 0,
        DurationMs = 10,
        Framework = new FrameworkInfo("aspnetcore", null),
        Queries = [query],
        Summary = new ProfileSummary(1, 1, 0, 0, null),
    };

    private sealed class ShopContext() : DbContext(new DbContextOptionsBuilder<ShopContext>().UseNpgsql("Host=unused").Options)
    {
        public DbSet<Item> Items => Set<Item>();
        public DbSet<Tag> Tags => Set<Tag>();

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            modelBuilder.Entity<Item>().HasIndex(i => i.Slug).IsUnique();
            modelBuilder.Entity<Item>().HasIndex(i => i.Code).IsUnique();
            modelBuilder.Entity<Tag>().HasIndex(t => new { t.ItemId, t.Label }).IsUnique();
            modelBuilder.Entity<Item>().HasMany<Tag>().WithOne().HasForeignKey(t => t.ItemId);
            modelBuilder.Entity<Item>().HasMany<Photo>().WithOne().HasForeignKey(p => p.ItemId);
        }
    }

    private sealed class Item
    {
        public int Id { get; set; }
        public string Name { get; set; } = "";
        public string Slug { get; set; } = "";
        public string? Code { get; set; }
        public string? Note { get; set; }
        public int Score { get; set; }
        public DateTime CreatedAt { get; set; }
    }

    private sealed class Tag
    {
        public int Id { get; set; }
        public int ItemId { get; set; }
        public string Label { get; set; } = "";
    }

    private sealed class Photo
    {
        public int Id { get; set; }
        public int ItemId { get; set; }
    }
}
