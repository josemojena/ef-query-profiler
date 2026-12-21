using System.Collections.Immutable;
using EFQueryProfiler.Analysis;
using EFQueryProfiler.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata;
using Samples.Shared.Data;

namespace EFQueryProfiler.Tests.Analysis;

// Plans and catalogs built by hand, each with the one fact a rule looks at: the shapes PostgresPlanTests
// and PostgresCatalogTests read from a real PostgreSQL.
public sealed class PlanRulesTests
{
    private const string ByEmail = """SELECT u."Id" FROM "Users" AS u WHERE u."Email" = @email""";
    private static readonly Collation English = new("en_US", "libc", "en_US.utf8");
    private static readonly Collation Bytes = new("C", "libc", "C");

    [Fact]
    public void A_full_read_without_an_index_is_a_problem_on_a_big_table_and_a_note_on_a_small_one()
    {
        var big = Run(ByEmail, Plan(Scan("Users", rows: 1)), Users(50_000));
        var small = Run(ByEmail, Plan(Scan("Users", rows: 1)), Users(50));
        var smallAndMost = Run(ByEmail, Plan(Scan("Users", rows: 45)), Users(50));

        var missing = Assert.Single(big, f => f.Rule == "full-scan-missing-index");
        Assert.Equal("Reads every row of \"Users\" to find the ones it wants: no index has \"Email\".", missing.Message);
        Assert.Equal((0, "CREATE INDEX \"IX_Users_Email\" ON \"public\".\"Users\" (\"Email\");"), (missing.Step, missing.Fix!.Sql));
        Assert.DoesNotContain(big, f => f.Rule == "full-scan-small-table");
        Assert.Equal("Reads all 50 rows of \"Users\": cheap at this size, but no index has \"Email\", so it will read every row as the table grows.", Assert.Single(small, f => f.Rule == "full-scan-small-table").Message);
        Assert.DoesNotContain(small, f => f.Rule == "full-scan-missing-index");
        Assert.DoesNotContain(smallAndMost, f => f.Rule == "full-scan-small-table");
    }

    [Theory]
    [InlineData("""SELECT u."Id", u."Name" FROM "Users" AS u""", "")]
    [InlineData("""SELECT u."Id", u."Name" FROM "Users" AS u ORDER BY u."Name" """, "")]
    [InlineData("""SELECT u."Id" FROM "Users" AS u WHERE u."Name" LIKE '%ab%'""", "")]
    [InlineData("""SELECT u."Id" FROM "Users" AS u WHERE u."Name" LIKE '%ab%' ORDER BY u."Name" LIMIT 10""", "sort-without-index")]
    public void An_index_is_never_asked_for_only_because_every_row_is_read(string sql, string rules)
    {
        // Few rows expected, so only the missing narrowing condition keeps the index out.
        var plan = Plan(Step("Limit", StepKind.Limit, Step("Sort", StepKind.Sort, Scan("Users", rows: 100))));

        var found = Run(sql, sql.Contains("LIMIT", StringComparison.Ordinal) ? plan : Plan(Scan("Users", rows: 100)), Users(50_000));

        Assert.Equal(rules, string.Join(" ", found.Where(f => f.Fix?.Kind == "index").Select(f => f.Rule)));
    }

    [Theory]
    [InlineData(10, "full-scan-missing-index")]
    [InlineData(45_000, "")]
    public void An_index_is_not_asked_for_when_most_rows_match(double rows, string rules)
    {
        var found = Run(ByEmail, Plan(Scan("Users", rows: rows)), Users(50_000));

        Assert.Equal(rules, string.Join(" ", found.Where(f => f.Fix?.Kind == "index").Select(f => f.Rule)));
    }

    [Theory]
    [InlineData("expected", "full-scan-index-skipped")]
    [InlineData("broad", "full-scan-broad-filter")]
    [InlineData("unanalyzed", "full-scan-unanalyzed never-analyzed")]
    [InlineData("stale", "stale-statistics-scan")]
    [InlineData("generic", "full-scan-index-skipped planned-without-values")]
    [InlineData("small", "full-scan-index-skipped-small")]
    [InlineData("small and broad", "")]
    public void A_full_read_despite_an_index_is_explained_by_what_the_planner_knew(string state, string rules)
    {
        var table = Users(state.StartsWith("small", StringComparison.Ordinal) ? 500 : 50_000, Btree("IX_Users_Email", "Email")) with
        {
            Analyzed = state != "unanalyzed",
            Modified = state == "stale" ? 9_000 : 10,
            AnalyzeAfter = 5_050,
        };
        var rows = state.Contains("broad", StringComparison.Ordinal) ? table.Rows!.Value * 0.6 : 3;

        var found = Run(ByEmail, Plan(Scan("Users", rows: rows)) with { Generic = state == "generic" }, table);

        Assert.Equal(rules.Split(' ', StringSplitOptions.RemoveEmptyEntries).Order(), found.Select(f => f.Rule).Order());
    }

    [Fact]
    public void A_read_through_its_index_says_nothing()
    {
        var found = Run(ByEmail, Plan(Scan("Users", Access.Index, 1, "IX_Users_Email", lookup: "(\"Email\" = $1)")), Users(50_000, Btree("IX_Users_Email", "Email")));

        Assert.Empty(found);
    }

    [Fact]
    public void A_table_without_statistics_says_so_once_it_is_known_to_the_catalog()
    {
        var found = Run(ByEmail, Plan(Scan("Users", Access.Index, 1, "IX_Users_Email")), Users(50_000, Btree("IX_Users_Email", "Email")) with { Analyzed = false });
        var analyzed = Run(ByEmail, Plan(Scan("Users", Access.Index, 1, "IX_Users_Email")), Users(50_000, Btree("IX_Users_Email", "Email")));

        var never = Assert.Single(found);
        Assert.Equal(("never-analyzed", "ANALYZE \"public\".\"Users\";"), (never.Rule, never.Fix!.Sql));
        Assert.Empty(analyzed);
    }

    [Fact]
    public void The_inner_side_of_a_nested_loop_without_an_index_is_read_again_for_every_row()
    {
        const string sql = """SELECT u."Name", p."Title" FROM "Users" AS u INNER JOIN "Posts" AS p ON u."Id" = p."AuthorId" WHERE u."Email" = @email""";
        var loop = Plan(Step("Nested Loop (Inner)", StepKind.Join, Scan("Users", rows: 1), Scan("Posts", rows: 5)));
        var hash = Plan(Step("Hash Join (Inner)", StepKind.Join, Scan("Posts", rows: 5), Step("Hash", StepKind.Other, Scan("Users", Access.Index, 1, "IX_Users_Email"))));
        var users = Users(50_000, Btree("IX_Users_Email", "Email"));

        var looped = Run(sql, loop, Users(50_000), Posts(200_000));
        var join = Assert.Single(looped, f => f.Rule == "join-without-index");
        var once = Run(sql, hash, users, Posts(200_000));

        Assert.Equal("Reads \"Posts\" again for every row it is joined with: no index has \"AuthorId\".", join.Message);
        Assert.Equal(2, join.Step);
        // The outer side is read once: its own full read is a full read, not a join's.
        Assert.Equal("Users", Assert.Single(looped, f => f.Rule == "full-scan-missing-index").Table);
        Assert.DoesNotContain(once, f => f.Rule == "join-without-index");
        Assert.Contains(once, f => f.Rule == "full-scan-missing-index" && f.Table == "Posts");
    }

    [Fact]
    public void An_index_that_has_the_join_column_second_cannot_look_it_up()
    {
        const string sql = """SELECT u."Name", p."Title" FROM "Users" AS u INNER JOIN "Posts" AS p ON u."Id" = p."AuthorId" WHERE u."Email" = @email""";
        var loop = Plan(Step("Nested Loop (Inner)", StepKind.Join, Scan("Users", Access.Index, 1, "IX_Users_Email"), Scan("Posts", rows: 5)));
        var users = Users(50_000, Btree("IX_Users_Email", "Email"));

        var buried = Run(sql, loop, users, Posts(200_000, Btree("IX_Posts_Title_AuthorId", "Title", "AuthorId")));
        var leading = Run(sql, loop, users, Posts(200_000, Btree("IX_Posts_AuthorId_Title", "AuthorId", "Title")));

        Assert.Equal(
            "Reads \"Posts\" again for every joined row: the index \"IX_Posts_Title_AuthorId\" has \"AuthorId\", but after \"Title\", so it cannot look them up.",
            Assert.Single(buried, f => f.Rule == "buried-join").Message);
        Assert.DoesNotContain(buried, f => f.Rule == "join-without-index");
        Assert.DoesNotContain(leading, f => f.Rule is "buried-join" or "join-without-index");
    }

    [Theory]
    [InlineData(17, "and PostgreSQL searches an index from its first column.")]
    [InlineData(18, "and PostgreSQL 18 skips through such an index only when \"Name\" has few distinct values.")]
    public void A_column_second_in_an_index_is_said_by_what_the_server_s_version_can_do(int major, string ending)
    {
        var table = Users(50_000, Btree("IX_Users_Name_Email", "Name", "Email"));

        var found = Run(ByEmail, Plan(Scan("Users", rows: 1)), table, version: new Version(major, 0));
        var first = Run(ByEmail, Plan(Scan("Users", rows: 1)), Users(50_000, Btree("IX_Users_Email_Name", "Email", "Name")), version: new Version(major, 0));

        var buried = Assert.Single(found, f => f.Rule == "buried-column");
        Assert.EndsWith(ending, buried.Message);
        Assert.DoesNotContain(found, f => f.Rule == "full-scan-missing-index");
        Assert.DoesNotContain(first, f => f.Rule == "buried-column");
    }

    [Fact]
    public void A_write_that_reads_every_row_to_find_its_rows_is_a_problem()
    {
        const string sql = """UPDATE "Users" SET "Name" = @p0 WHERE "Email" = @p1""";
        var plan = Plan(Step("Update", StepKind.Write, Scan("Users", rows: 1)));

        var found = Run(sql, plan, Users(50_000));
        var indexed = Run(sql, plan with { Steps = [Step("Update", StepKind.Write, Scan("Users", Access.Index, 1, "IX_Users_Email"))] }, Users(50_000, Btree("IX_Users_Email", "Email")));

        var most = Run(sql, plan with { Steps = [Step("Update", StepKind.Write, Scan("Users", rows: 40_000))] }, Users(50_000));

        Assert.Equal(["write-scan"], found.Select(f => f.Rule));
        Assert.Empty(most);
        Assert.Equal("Reads every row of \"Users\" to find the rows to change: no index has \"Email\".", found[0].Message);
        Assert.Empty(indexed);
    }

    [Fact]
    public void Reading_a_whole_index_to_filter_is_noted_unless_a_limit_stops_it()
    {
        var plan = Plan(Scan("Users", Access.IndexFull, 1, "PK_Users", filter: "(\"Email\" = $1)"));

        var found = Run(ByEmail + " ORDER BY u.\"Id\"", plan, Users(50_000));
        var limited = Run(ByEmail + " ORDER BY u.\"Id\" LIMIT 1", plan, Users(50_000));

        Assert.Equal(
            "Reads every entry of the index \"PK_Users\" on \"Users\": none starts with the columns it filters on, \"Email\", \"Id\".",
            Assert.Single(found, f => f.Rule == "full-index-scan").Message);
        Assert.DoesNotContain(limited, f => f.Rule == "full-index-scan");
    }

    [Fact]
    public void Sorting_every_row_for_the_first_few_asks_for_an_index_in_that_order()
    {
        const string sql = """SELECT u."Id" FROM "Users" AS u ORDER BY u."Name" LIMIT @p""";
        var plan = Plan(Step("Limit", StepKind.Limit, Step("Sort", StepKind.Sort, Scan("Users", rows: 50_000))));

        var sort = Assert.Single(Run(sql, plan, Users(50_000)), f => f.Rule == "sort-without-index");
        var indexed = Run(sql, plan, Users(50_000, Btree("IX_Users_Name", "Name")));

        Assert.Equal("Sorts every matching row to return the first ones: an index on \"Name\" gives them in order and stops at the limit.", sort.Message);
        Assert.Equal(1, sort.Step);
        Assert.DoesNotContain(indexed, f => f.Rule == "sort-without-index");
    }

    [Fact]
    public void An_index_that_begins_another_or_repeats_it_is_one_more_to_update()
    {
        var table = Users(50_000, Btree("IX_A_Email", "Email"), Btree("IX_B_Email", "Email"), Btree("IX_Users_Email_Name", "Email", "Name"), Btree("IX_Users_Name", "Name") with { Unique = true });

        var found = Run(ByEmail, Plan(Scan("Users", Access.Index, 1, "IX_A_Email")), table).Where(f => f.About == "table").ToList();

        Assert.Equal(["duplicate-index", "redundant-index", "redundant-index"], found.Select(f => f.Rule).Order());
        Assert.Contains(found, f => f.Message == "The indexes \"IX_B_Email\" and \"IX_A_Email\" on \"Users\" have the same columns, order and operator classes: every write updates both.");
        Assert.Equal("DROP INDEX \"public\".\"IX_B_Email\";", found.Single(f => f.Rule == "duplicate-index").Fix!.Sql);
        Assert.DoesNotContain(found, f => f.Message.Contains("\"IX_Users_Name\" on", StringComparison.Ordinal));
    }

    [Fact]
    public void Indexes_in_another_order_or_unique_ones_are_neither_duplicate_nor_redundant()
    {
        var descending = Btree("IX_Users_Email_desc", "Email") with { Parts = ["\"Email\" DESC"] };
        var table = Users(50_000, Btree("IX_Users_Email", "Email") with { Unique = true }, descending, Btree("IX_Users_Email_Name", "Email", "Name") with { Unique = true });

        var found = Run(ByEmail, Plan(Scan("Users", Access.Index, 1, "IX_Users_Email")), table);

        Assert.DoesNotContain(found, f => f.Rule is "duplicate-index" or "redundant-index");
    }

    [Fact]
    public void A_fixed_start_on_a_column_that_sorts_by_language_needs_a_pattern_index()
    {
        const string sql = """SELECT u."Id" FROM "Users" AS u WHERE u."Name" LIKE @name""";
        var english = Users(50_000) with { Columns = [new CatalogColumn("Name", "text", false, English)] };
        var plan = Plan(Scan("Users", rows: 10));

        var none = Run(sql, plan, english, values: ("name", "ab%"));
        var plain = Run(sql, plan, english with { Indexes = [Btree("IX_Users_Name", "Name") with { Collations = [English] }] }, values: ("name", "ab%"));
        var pattern = Run(sql, plan, english with { Indexes = [Btree("IX_Users_Name", "Name") with { Collations = [English], OperatorClasses = ["text_pattern_ops"] }] }, values: ("name", "ab%"));
        var bytes = Run(sql, plan, Users(50_000) with { Columns = [new CatalogColumn("Name", "text", false, Bytes)] }, values: ("name", "ab%"));
        var hidden = Run(sql, plan, english);
        var anyFirst = Run(sql, plan, english, values: ("name", "_b%"));

        var needs = Assert.Single(none, f => f.Rule == "full-scan-needs-pattern-ops");
        Assert.Contains("only an index with text_pattern_ops, or the C collation, serves LIKE", needs.Message);
        Assert.Equal("CREATE INDEX \"IX_Users_Name_pattern\" ON \"public\".\"Users\" (\"Name\" text_pattern_ops);", needs.Fix!.Sql);
        Assert.Equal(
            "LIKE with a fixed start on \"Name\" could read a range of \"IX_Users_Name\", but the column sorts by a language's rules: only an index with text_pattern_ops, or the C collation, serves LIKE.",
            Assert.Single(plain, f => f.Rule == "prefix-needs-pattern-ops").Message);
        Assert.DoesNotContain(plain, f => f.Rule == "full-scan-needs-pattern-ops");
        Assert.DoesNotContain(pattern.Concat(bytes).Concat(hidden).Concat(anyFirst), f => f.Rule is "prefix-needs-pattern-ops" or "full-scan-needs-pattern-ops");
    }

    [Fact]
    public void With_the_ef_core_model_the_index_fixes_come_as_hasindex_first()
    {
        const string sql = """SELECT u."Id" FROM "Users" AS u WHERE u."Name" LIKE @name""";
        var english = Users(50_000) with { Columns = [new CatalogColumn("Name", "text", false, English)] };

        var needs = Assert.Single(Run(sql, Plan(Scan("Users", rows: 10)), english, values: ("name", "ab%"), model: SampleModel), f => f.Rule == "full-scan-needs-pattern-ops");
        var missing = Assert.Single(Run("""SELECT u."Id" FROM "Users" AS u WHERE u."Name" = @name""", Plan(Scan("Users", rows: 1)), Users(50_000), model: SampleModel), f => f.Rule == "full-scan-missing-index");

        Assert.Equal("modelBuilder.Entity<User>()\n    .HasIndex(u => u.Name)\n    .HasDatabaseName(\"IX_Users_Name_pattern\")\n    .HasOperators(\"text_pattern_ops\");", needs.Fix!.Code);
        Assert.Equal(("Add an index on \"Name\" to the User entity, then add a migration.", "modelBuilder.Entity<User>()\n    .HasIndex(u => u.Name);"), (missing.Fix!.Text, missing.Fix.Code));
        Assert.StartsWith("CREATE INDEX \"IX_Users_Name\"", missing.Fix.Sql);
    }

    [Theory]
    [InlineData(">", "full-scan-pattern-ops-index")]
    [InlineData("=", "")]
    public void A_pattern_index_serves_equality_and_like_but_not_a_range(string op, string rule)
    {
        var table = Users(50_000, Btree("IX_Users_Name_pattern", "Name") with { OperatorClasses = ["text_pattern_ops"] });

        var found = Run($"""SELECT u."Id" FROM "Users" AS u WHERE u."Name" {op} @name""", Plan(Scan("Users", rows: 10)), table);

        Assert.Equal(rule, string.Join(" ", found.Where(f => f.Rule == "full-scan-pattern-ops-index").Select(f => f.Rule)));
    }

    [Theory]
    [InlineData("C", "full-scan-collation-index")]
    [InlineData("en_US", "")]
    public void An_index_in_another_collation_than_the_column_s_does_not_serve_equality(string collation, string rule)
    {
        var table = Users(50_000, Btree("IX_Users_Name", "Name") with { Collations = [collation == "C" ? Bytes : English] }) with
        {
            Columns = [new CatalogColumn("Name", "text", false, English)],
        };

        var found = Run("""SELECT u."Id" FROM "Users" AS u WHERE u."Name" = @name""", Plan(Scan("Users", rows: 1)), table);

        Assert.Equal(rule, string.Join(" ", found.Where(f => f.Rule == "full-scan-collation-index").Select(f => f.Rule)));
        if (rule != "")
            Assert.Contains("the index holds it in the collation \"C\", and the query compares it in the column's, \"en_US\"", found[0].Message);
    }

    [Theory]
    [InlineData("pattern", "sort-pattern-ops-index")]
    [InlineData("collation", "sort-collation-index")]
    [InlineData("plain", "")]
    public void An_index_that_holds_the_column_otherwise_cannot_give_the_rows_in_order(string misfit, string rule)
    {
        var index = Btree("IX_Users_Name", "Name") with { Collations = [misfit == "collation" ? Bytes : English] };
        if (misfit == "pattern")
            index = index with { OperatorClasses = ["text_pattern_ops"] };
        var table = Users(50_000, index) with { Columns = [new CatalogColumn("Name", "text", false, English)] };
        var plan = Plan(Step("Limit", StepKind.Limit, Step("Sort", StepKind.Sort, Scan("Users", rows: 50_000))));

        var found = Run("""SELECT u."Id" FROM "Users" AS u ORDER BY u."Name" LIMIT 10""", plan, table);

        Assert.Equal(rule, string.Join(" ", found.Where(f => f.Rule.StartsWith("sort-", StringComparison.Ordinal)).Select(f => f.Rule)));
    }

    [Theory]
    [InlineData(true, "partial-index-parameter")]
    [InlineData(false, "")]
    public void A_partial_index_on_a_parameter_matters_only_when_the_connection_prepares_statements(bool prepares, string rule)
    {
        var table = Users(50_000, Btree("IX_Users_Score_high", "Score") with { Where = "(\"Score\" > 10)" });

        var found = Run("""SELECT u."Id" FROM "Users" AS u WHERE u."Score" > @min""", Plan(Scan("Users", Access.Index, 1, "IX_Users_Score_high")), table, prepares: prepares);

        Assert.Equal(rule, string.Join(" ", found.Where(f => f.Rule == "partial-index-parameter").Select(f => f.Rule)));
        if (prepares)
            Assert.Equal("SET plan_cache_mode = force_custom_plan;", found.Single(f => f.Rule == rule).Fix!.Sql);
    }

    [Theory]
    [InlineData("Host=db;Username=app;Max Auto Prepare=20", true)]
    [InlineData("Host=db;MaxAutoPrepare=5", true)]
    [InlineData("Host=db;Max Auto Prepare=0", false)]
    [InlineData("Host=db;Username=app", false)]
    [InlineData("", false)]
    public void A_connection_prepares_statements_only_when_its_string_sets_max_auto_prepare(string connectionString, bool prepares) =>
        Assert.Equal(prepares, PlanContext.PreparesStatements(connectionString));

    [Fact]
    public void Counting_every_row_of_a_big_table_is_noted_and_a_filtered_or_small_count_is_not()
    {
        const string count = """SELECT count(*)::int FROM "Users" AS u""";
        var plan = Plan(Step("Aggregate", StepKind.Group, Scan("Users", rows: 50_000)));

        var found = Run(count, plan, Users(50_000));
        var filtered = Run(count + """ WHERE u."Email" = @email""", plan, Users(50_000));
        var small = Run(count, plan, Users(500));

        Assert.Equal("Counts all 50,000 rows of \"Users\": PostgreSQL reads the whole table, or a whole index, on every call.", Assert.Single(found, f => f.Rule == "count-every-row").Message);
        Assert.DoesNotContain(filtered.Concat(small), f => f.Rule == "count-every-row");
    }

    [Fact]
    public void A_foreign_key_without_an_index_is_noted_about_its_table()
    {
        var key = new CatalogForeignKey("FK_Posts_Users_AuthorId", ["AuthorId"], new KeyTarget("Users", ["Id"]));
        const string sql = """SELECT p."Title" FROM "Posts" AS p WHERE p."Id" = @id""";
        var plan = Plan(Scan("Posts", Access.Unique, 1, "PK_Posts"));

        var found = Assert.Single(Run(sql, plan, Posts(1000) with { ForeignKeys = [key] }), f => f.Rule == "foreign-key-without-index");
        var indexed = Run(sql, plan, Posts(1000, Btree("IX_Posts_AuthorId", "AuthorId")) with { ForeignKeys = [key] });
        var second = Run(sql, plan, Posts(1000, Btree("IX_Posts_Title_AuthorId", "Title", "AuthorId")) with { ForeignKeys = [key] });

        Assert.Equal(("table", "Posts"), (found.About, found.Table));
        Assert.Equal("\"Posts\".\"AuthorId\" references \"Users\" with no index: PostgreSQL does not create one, so a join on it, or a delete in \"Users\", reads all of \"Posts\".", found.Message);
        Assert.Equal("CREATE INDEX \"IX_Posts_AuthorId\" ON \"public\".\"Posts\" (\"AuthorId\");", found.Fix!.Sql);
        Assert.DoesNotContain(indexed, f => f.Rule == "foreign-key-without-index");
        Assert.Contains(second, f => f.Rule == "foreign-key-without-index");
    }

    [Fact]
    public void An_invalid_index_is_a_problem_to_build_again_and_a_valid_one_is_not()
    {
        var found = Run(ByEmail, Plan(Scan("Users", Access.Index, 1, "PK_Users")), Users(50_000, Btree("IX_Users_Email", "Email") with { Valid = false, Unique = true }));
        var valid = Run(ByEmail, Plan(Scan("Users", Access.Index, 1, "IX_Users_Email")), Users(50_000, Btree("IX_Users_Email", "Email")));

        var invalid = Assert.Single(found, f => f.Rule == "invalid-index");
        Assert.Equal((Severity.Problem, "REINDEX INDEX CONCURRENTLY \"public\".\"IX_Users_Email\";"), (invalid.Severity, invalid.Fix!.Sql));
        Assert.DoesNotContain(valid, f => f.Rule == "invalid-index");
    }

    [Theory]
    [InlineData("*", 12, true)]
    [InlineData("postgres", 12, true)]
    [InlineData("postgres@18", 17, false)]
    [InlineData("postgres@18", 18, true)]
    [InlineData("postgres@<18", 17, true)]
    [InlineData("postgres@<18", 18, false)]
    [InlineData("mysql", 18, false)]
    public void A_rule_applies_to_the_engines_and_versions_it_names(string applies, int major, bool expected) =>
        Assert.Equal(expected, PlanRules.Applies(applies, new Version(major, 0)));

    [Fact]
    public void Every_plan_rule_has_a_unique_id_per_version_and_postgres_rules_link_the_manual()
    {
        Assert.Equal(PlanRules.All.Length, PlanRules.All.Select(r => (r.Id, r.Applies)).Distinct().Count());
        Assert.All(PlanRules.All.Where(r => r.Applies != "*"), r => Assert.StartsWith("https://www.postgresql.org/docs/current/", r.Docs));
    }

    private static ImmutableArray<Finding> Run(
        string sql, Plan plan, CatalogTable table, CatalogTable? other = null, Version? version = null, (string Name, object? Value) values = default, bool prepares = false, IModel? model = null)
    {
        var shown = values.Name is not null;
        var query = new QueryRecord
        {
            Id = "q_1",
            Sql = sql,
            Fingerprint = "f",
            StartMs = 0,
            Outcome = QueryOutcome.Completed,
            ValuesShown = shown,
            ParamNames = shown ? ["@" + values.Name] : [],
            Params = shown ? [values.Value] : [],
            Model = model,
        };
        ImmutableArray<CatalogTable> tables = other is null ? [table] : [table, other];
        return PlanRules.Findings(new PlanContext(new HintContext(query, SqlQuery.Parse(sql)), plan, tables, version ?? new Version(18, 0), prepares));
    }

    private static readonly IModel SampleModel =
        new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql("Host=localhost").Options).Model;

    private static Plan Plan(params PlanStep[] steps) => new("postgres", "18.0", false, false, false, null, [.. steps], "[]");

    private static PlanStep Step(string label, StepKind kind, params PlanStep[] children) => new(label, kind) { Children = [.. children] };

    private static PlanStep Scan(string table, Access access = Access.Full, double rows = 10, string? index = null, string? filter = null, string? lookup = null) =>
        new(access == Access.Full ? "Seq Scan" : "Index Scan", StepKind.Read)
        {
            Relation = table,
            Table = table[..1].ToLowerInvariant(),
            Access = access,
            Rows = rows,
            Index = index,
            Filter = filter,
            Lookup = lookup,
        };

    private static CatalogTable Users(double rows, params CatalogIndex[] indexes) =>
        Table("Users", rows, ["Id", "Email", "Name", "Score"], [Btree("PK_Users", "Id") with { Primary = true, Unique = true }, .. indexes]);

    private static CatalogTable Posts(double rows, params CatalogIndex[] indexes) =>
        Table("Posts", rows, ["Id", "AuthorId", "Title"], [Btree("PK_Posts", "Id") with { Primary = true, Unique = true }, .. indexes]);

    private static CatalogTable Table(string name, double rows, string[] columns, CatalogIndex[] indexes) =>
        new("public", name, rows, true, null, 0, 50 + 0.1 * rows, [.. columns.Select(c => new CatalogColumn(c, "text", false))], [.. indexes], [], []);

    private static CatalogIndex Btree(string name, params string[] columns) =>
        new(name, [.. columns], false, false, false, "btree", [.. columns.Select(c => $"\"{c}\"")], [.. columns.Select(_ => "text_ops")], [.. columns.Select(_ => (Collation?)null)]);
}
