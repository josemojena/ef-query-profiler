using EFQueryProfiler.Analysis;
using EFQueryProfiler.Tests.Infrastructure;
using Npgsql;

namespace EFQueryProfiler.Tests.Analysis;

public sealed class PostgresCatalogTests(PostgresFixture postgres)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Reads_a_table_s_columns_indexes_keys_and_statistics_as_postgres_defines_them()
    {
        await using var connection = await OpenAsync();
        await RunAsync(connection, """
            CREATE TABLE "CatalogArticles" (
              "Id" int PRIMARY KEY,
              "Slug" varchar(80) NOT NULL,
              "Code" text COLLATE "C",
              "Body" text COLLATE "und-x-icu",
              "AuthorId" int REFERENCES "Users" ("Id"),
              "Score" int);
            CREATE INDEX "IX_CatalogArticles_Slug_pattern" ON "CatalogArticles" ("Slug" varchar_pattern_ops);
            CREATE INDEX "IX_CatalogArticles_Score_high" ON "CatalogArticles" ("Score" DESC) WHERE "Score" > 10;
            CREATE INDEX "IX_CatalogArticles_lower" ON "CatalogArticles" (lower("Slug")) INCLUDE ("Score");
            CREATE INDEX "IX_CatalogArticles_Body_C" ON "CatalogArticles" ("Body" COLLATE "C");
            CREATE STATISTICS "ST_CatalogArticles" ON "AuthorId", "Score" FROM "CatalogArticles";
            INSERT INTO "CatalogArticles" SELECT n, 'a' || n, 'c', 'b', NULL, n % 3 FROM generate_series(1, 30) n;
            """);
        // Building a unique index on duplicates fails half way, and leaves the index there, invalid.
        await Assert.ThrowsAsync<PostgresException>(() => RunAsync(connection, """CREATE UNIQUE INDEX CONCURRENTLY "IX_CatalogArticles_Score_unique" ON "CatalogArticles" ("Score")"""));

        var table = Assert.Single(await PostgresCatalog.ReadAsync(connection, null, ["CatalogArticles", "NoSuchTable"], Ct));

        Assert.Equal(("public", false), (table.Schema, table.Analyzed));
        Assert.Equal(["Id", "Slug", "Code", "Body", "AuthorId", "Score"], table.Columns.Select(c => c.Name));
        Assert.Equal(("character varying(80)", false), (table.Column("Slug")!.Type, table.Column("Slug")!.Nullable));
        Assert.Equal(new Collation("C", "libc", "C"), table.Column("Code")!.Collation);
        Assert.Equal(("und-x-icu", "icu", true), (table.Column("Body")!.Collation!.Name, table.Column("Body")!.Collation!.Provider, table.Column("Body")!.Collation!.ByLanguage));
        Assert.Null(table.Column("Id")!.Collation);

        var indexes = table.Indexes.ToDictionary(i => i.Name);
        Assert.Equal(
            ["CatalogArticles_pkey", "IX_CatalogArticles_Body_C", "IX_CatalogArticles_Score_high", "IX_CatalogArticles_Score_unique", "IX_CatalogArticles_Slug_pattern", "IX_CatalogArticles_lower"],
            indexes.Keys.Order(StringComparer.Ordinal));
        Assert.Equal(["Slug"], indexes["IX_CatalogArticles_Slug_pattern"].Columns);
        Assert.Equal(["varchar_pattern_ops"], indexes["IX_CatalogArticles_Slug_pattern"].OperatorClasses);
        Assert.Equal(["\"Slug\" varchar_pattern_ops"], indexes["IX_CatalogArticles_Slug_pattern"].Parts);
        Assert.Equal("(\"Score\" > 10)", indexes["IX_CatalogArticles_Score_high"].Where);
        Assert.Equal(["\"Score\" DESC"], indexes["IX_CatalogArticles_Score_high"].Parts);
        Assert.True(indexes["IX_CatalogArticles_lower"].Expression);
        Assert.Equal(["lower(\"Slug\"::text)"], indexes["IX_CatalogArticles_lower"].Columns);
        Assert.Equal(["Score"], indexes["IX_CatalogArticles_lower"].Include!.Value);
        Assert.Equal("C", indexes["IX_CatalogArticles_Body_C"].Collations[0]!.Name);
        Assert.Equal((false, true), (indexes["IX_CatalogArticles_Score_unique"].Valid, indexes["IX_CatalogArticles_Score_unique"].Unique));
        Assert.Equal((true, true, "btree"), (indexes["CatalogArticles_pkey"].Primary, indexes["CatalogArticles_pkey"].Ordered, indexes["CatalogArticles_pkey"].Method));
        Assert.False(indexes["IX_CatalogArticles_Score_unique"].Ordered);

        var key = Assert.Single(table.ForeignKeys);
        Assert.Equal(["AuthorId"], key.Columns);
        Assert.Equal(("Users", "Id"), (key.References.Table, Assert.Single(key.References.Columns)));
        Assert.Equal(["AuthorId", "Score"], Assert.Single(table.Statistics).Columns);
    }

    [Fact]
    public async Task Knows_when_a_table_was_analyzed_and_how_many_rows_changed_since()
    {
        await using var connection = await OpenAsync();
        await RunAsync(connection, """
            CREATE TABLE "CatalogCounts" ("Id" int PRIMARY KEY);
            INSERT INTO "CatalogCounts" SELECT generate_series(1, 2000);
            ANALYZE "CatalogCounts";
            """);

        var analyzed = Assert.Single(await PostgresCatalog.ReadAsync(connection, null, ["CatalogCounts"], Ct));

        Assert.True(analyzed.Analyzed);
        Assert.Equal(2000, analyzed.Rows);
        // autovacuum_analyze_threshold 50 + scale factor 0.1 × 2,000 rows.
        Assert.Equal(250, analyzed.AnalyzeAfter);
    }

    [Theory]
    [InlineData("CREATE INDEX x ON t USING btree (a, b DESC, c text_pattern_ops)", new[] { "a", "b DESC", "c text_pattern_ops" })]
    [InlineData("CREATE INDEX x ON public.t USING btree (lower((a)::text), coalesce(b, 0)) WHERE (c > 1)", new[] { "lower((a)::text)", "coalesce(b, 0)" })]
    [InlineData("not an index", new string[0])]
    public void Splits_an_index_definition_into_its_key_parts(string definition, string[] parts) =>
        Assert.Equal(parts, PostgresCatalog.KeyParts(definition));

    private async Task<NpgsqlConnection> OpenAsync()
    {
        var connection = new NpgsqlConnection(postgres.ConnectionString);
        await connection.OpenAsync(Ct);
        return connection;
    }

    private static async Task RunAsync(NpgsqlConnection connection, string sql)
    {
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(Ct);
    }
}
