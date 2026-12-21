using System.Collections.Immutable;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EFQueryProfiler.Api;
using EFQueryProfiler.Capture;
using EFQueryProfiler.Storage;
using EFQueryProfiler.Tests.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Samples.Shared.Data;

namespace EFQueryProfiler.Tests.Api;

public sealed class AnalysisApiTests(PostgresFixture postgres)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Hidden_values_get_the_plan_postgres_would_use_for_any_of_them()
    {
        await using var app = await StartAsync(services => services.AddDbContext<AppDbContext>(db => db.UseNpgsql(postgres.ConnectionString)));
        var (token, queries) = await RunAsync(app, "/search?text=abc");

        var (status, analysis) = await AnalyzeAsync(app, token, queries[0]);

        Assert.Equal(HttpStatusCode.OK, status);
        await using var connection = new NpgsqlConnection(postgres.ConnectionString);
        await connection.OpenAsync(Ct);
        Assert.Equal(("postgres", connection.PostgreSqlVersion.Major.ToString()), (analysis.GetProperty("engine").GetString(), analysis.GetProperty("version").GetString()!.Split('.')[0]));
        var plan = analysis.GetProperty("plan");
        Assert.Equal((false, true, false), (plan.GetProperty("measured").GetBoolean(), plan.GetProperty("generic").GetBoolean(), plan.GetProperty("approximate").GetBoolean()));
        var scan = Steps(plan).Single(s => s.GetProperty("kind").GetString() == "read");
        Assert.Equal(("Users", "full"), (scan.GetProperty("relation").GetString(), scan.GetProperty("access").GetString()));
        Assert.Contains("~~ $1", scan.GetProperty("filter").GetString());
        // The SQL's own hint, and what the plan and the catalog add.
        var rules = analysis.GetProperty("findings").EnumerateArray().Select(f => f.GetProperty("rule").GetString()).ToList();
        Assert.Contains("leading-wildcard", rules);
        Assert.Contains("sort-without-index", rules);
    }

    [Fact]
    public async Task Shown_values_are_planned_as_they_were_sent()
    {
        await using var app = await StartAsync(services => services.AddDbContext<AppDbContext>(db => db.UseNpgsql(postgres.ConnectionString).EnableSensitiveDataLogging()));
        var (token, queries) = await RunAsync(app, "/search?text=abc");

        var plan = (await AnalyzeAsync(app, token, queries[0])).Analysis.GetProperty("plan");

        Assert.False(plan.GetProperty("generic").GetBoolean());
        Assert.Contains("'%abc%'", Steps(plan).Single(s => s.GetProperty("kind").GetString() == "read").GetProperty("filter").GetString());
    }

    [Fact]
    public async Task Explaining_leaves_no_trace_in_the_profiles_the_data_or_the_connection()
    {
        // One pooled connection that keeps its state: the app's next query gets the very connection the plan was asked on.
        var connection = new NpgsqlConnectionStringBuilder(postgres.ConnectionString) { MaxPoolSize = 1, NoResetOnClose = true }.ConnectionString;
        await using var app = await StartAsync(services => services.AddDbContext<AppDbContext>(db => db.UseNpgsql(connection)));
        var (token, queries) = await RunAsync(app, "/rename");
        var update = queries.Single(q => q.Sql.StartsWith("UPDATE", StringComparison.Ordinal));

        var (status, analysis) = await AnalyzeAsync(app, token, update);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal("Update", Steps(analysis.GetProperty("plan")).First().GetProperty("label").GetString());
        Assert.Single(app.History.Snapshot());
        Assert.Equal(queries.Length, (await app.WaitForProfileAsync(token)).Queries.Length);
        await using var scope = app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        Assert.NotEqual("renamed", (await db.Users.SingleAsync(u => u.Id == 1, Ct)).Name);
        Assert.Equal(0, await db.Database.SqlQuery<int>($"SELECT count(*)::int AS \"Value\" FROM pg_prepared_statements WHERE name LIKE 'ef_query_profiler%'").SingleAsync(Ct));
    }

    [Fact]
    public async Task A_save_that_sends_several_statements_has_no_plan_and_says_why()
    {
        await using var app = await StartAsync(services => services.AddDbContext<AppDbContext>(db => db.UseNpgsql(postgres.ConnectionString)));
        var (token, queries) = await RunAsync(app, "/rename");
        var batch = queries.Single(q => q.Sql.StartsWith("INSERT", StringComparison.Ordinal));

        var analysis = (await AnalyzeAsync(app, token, batch)).Analysis;

        Assert.False(analysis.TryGetProperty("plan", out _));
        Assert.Equal("not_explainable", analysis.GetProperty("noPlan").GetProperty("problem").GetString());
    }

    [Theory]
    [InlineData("factory")]
    [InlineData("pool")]
    public async Task A_context_from_a_factory_or_a_pool_can_be_asked(string registration)
    {
        await using var app = await StartAsync(services => _ = registration == "factory"
            ? services.AddDbContextFactory<AppDbContext>(db => db.UseNpgsql(postgres.ConnectionString))
            : services.AddDbContextPool<AppDbContext>(db => db.UseNpgsql(postgres.ConnectionString)));
        var (token, queries) = await RunAsync(app, "/search?text=abc");

        var (status, analysis) = await AnalyzeAsync(app, token, queries[0]);

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.True(analysis.TryGetProperty("plan", out _));
    }

    [Fact]
    public async Task Only_the_panel_can_ask_and_only_about_a_query_it_has()
    {
        await using var app = await StartAsync(services => services.AddDbContext<AppDbContext>(db => db.UseNpgsql(postgres.ConnectionString)));
        var (token, queries) = await RunAsync(app, "/search?text=abc");

        var profile = await app.Client.GetFromJsonAsync<JsonElement>($"/_profiler/api/profiles/{token}", Ct);
        var forbidden = await app.Client.GetAsync($"/_profiler/api/profiles/{token}/queries/{queries[0].Id}/analysis", Ct);
        var unknown = await AnalyzeAsync(app, token, queries[0] with { Id = "q_99" });
        var measured = (await AnalyzeAsync(app, token, queries[0], measure: true)).Analysis;

        Assert.Equal(
            """{"id":"AppDbContext","provider":"postgres","measurable":false}""",
            profile.GetProperty("queries")[0].GetProperty("database").GetRawText());
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, unknown.Status);
        Assert.Equal("not_measurable", measured.GetProperty("noPlan").GetProperty("problem").GetString());
    }

    [Fact]
    public async Task The_catalog_tells_the_rules_what_the_plan_alone_cannot_and_the_index_they_ask_for_changes_the_plan()
    {
        await using (var setup = new NpgsqlConnection(postgres.ConnectionString))
        {
            await setup.OpenAsync(Ct);
            await using var create = new NpgsqlCommand("""
                CREATE TABLE "AnalysisNotes" ("Id" int PRIMARY KEY, "Tag" text NOT NULL);
                INSERT INTO "AnalysisNotes" SELECT n, 'tag' || n FROM generate_series(1, 5000) n;
                ANALYZE "AnalysisNotes";
                """, setup);
            await create.ExecuteNonQueryAsync(Ct);
        }
        await using var app = await ProfiledApp.StartAsync(
            web => web.MapGet("/notes", (AppDbContext db, string tag, CancellationToken ct) =>
                db.Database.SqlQuery<int>($"SELECT n.\"Id\" AS \"Value\" FROM \"AnalysisNotes\" AS n WHERE n.\"Tag\" = {tag}").ToListAsync(ct)),
            services: services => services.AddDbContext<AppDbContext>(db => db.UseNpgsql(postgres.ConnectionString)));
        var (token, queries) = await RunAsync(app, "/notes?tag=tag7");

        var before = (await AnalyzeAsync(app, token, queries[0])).Analysis;
        var missing = before.GetProperty("findings").EnumerateArray().Single(f => f.GetProperty("rule").GetString() == "full-scan-missing-index");
        var sql = missing.GetProperty("fix").GetProperty("sql").GetString()!;
        await using (var setup = new NpgsqlConnection(postgres.ConnectionString))
        {
            await setup.OpenAsync(Ct);
            await using var index = new NpgsqlCommand(sql + """ ANALYZE "AnalysisNotes";""", setup);
            await index.ExecuteNonQueryAsync(Ct);
        }
        var after = (await AnalyzeAsync(app, token, queries[0])).Analysis;

        var table = Assert.Single(before.GetProperty("tables").EnumerateArray());
        Assert.Equal(("AnalysisNotes", 5000, true), (table.GetProperty("name").GetString(), table.GetProperty("rows").GetInt32(), table.GetProperty("analyzed").GetBoolean()));
        Assert.Equal("Reads every row of \"AnalysisNotes\" to find the ones it wants: no index has \"Tag\".", missing.GetProperty("message").GetString());
        Assert.Equal("full", Steps(before.GetProperty("plan")).ElementAt(missing.GetProperty("step").GetInt32()).GetProperty("access").GetString());
        Assert.Equal("CREATE INDEX \"IX_AnalysisNotes_Tag\" ON \"public\".\"AnalysisNotes\" (\"Tag\");", sql);
        Assert.Contains(Steps(after.GetProperty("plan")), s => s.TryGetProperty("index", out var used) && used.GetString() == "IX_AnalysisNotes_Tag");
        Assert.DoesNotContain(after.GetProperty("findings").EnumerateArray(), f => f.GetProperty("rule").GetString() == "full-scan-missing-index");
    }

    [Fact]
    public async Task A_query_on_a_view_is_judged_by_the_table_the_plan_reads()
    {
        await using (var setup = new NpgsqlConnection(postgres.ConnectionString))
        {
            await setup.OpenAsync(Ct);
            await using var create = new NpgsqlCommand("""
                CREATE TABLE "AnalysisArchive" ("Id" int PRIMARY KEY, "Tag" text NOT NULL) WITH (autovacuum_enabled = false);
                INSERT INTO "AnalysisArchive" SELECT n, 'tag' || n FROM generate_series(1, 3000) n;
                CREATE VIEW "AnalysisArchiveView" AS SELECT "Id", "Tag" FROM "AnalysisArchive";
                """, setup);
            await create.ExecuteNonQueryAsync(Ct);
        }
        await using var app = await ProfiledApp.StartAsync(
            web => web.MapGet("/archive", (AppDbContext db, string tag, CancellationToken ct) =>
                db.Database.SqlQuery<int>($"SELECT a.\"Id\" AS \"Value\" FROM \"AnalysisArchiveView\" AS a WHERE a.\"Tag\" = {tag}").ToListAsync(ct)),
            services: services => services.AddDbContext<AppDbContext>(db => db.UseNpgsql(postgres.ConnectionString)));
        var (token, queries) = await RunAsync(app, "/archive?tag=tag7");

        var analysis = (await AnalyzeAsync(app, token, queries[0])).Analysis;

        // The SQL names only the view: the table comes from the plan, and the catalog says it was never analyzed.
        Assert.Equal("AnalysisArchive", Assert.Single(analysis.GetProperty("tables").EnumerateArray()).GetProperty("name").GetString());
        Assert.Contains(analysis.GetProperty("findings").EnumerateArray(), f => f.GetProperty("rule").GetString() == "never-analyzed" && f.GetProperty("table").GetString() == "AnalysisArchive");
    }

    private static Task<ProfiledApp> StartAsync(Action<IServiceCollection> services) =>
        ProfiledApp.StartAsync(
            web =>
            {
                web.MapGet("/search", async (HttpContext http, string text, CancellationToken ct) =>
                {
                    await using var owned = http.RequestServices.GetService<IDbContextFactory<AppDbContext>>()?.CreateDbContext();
                    var db = owned ?? http.RequestServices.GetRequiredService<AppDbContext>();
                    await db.Users.Where(u => u.Name.Contains(text)).OrderBy(u => u.Name).Take(5).ToListAsync(ct);
                });
                web.MapGet("/rename", async (AppDbContext db, CancellationToken ct) =>
                {
                    await using var transaction = await db.Database.BeginTransactionAsync(ct);
                    await db.Users.Where(u => u.Id == 1).ExecuteUpdateAsync(set => set.SetProperty(u => u.Name, "renamed"), ct);
                    db.Posts.AddRange(new Post { Title = "a", AuthorId = 1 }, new Post { Title = "b", AuthorId = 1 });
                    await db.SaveChangesAsync(ct);
                    await transaction.RollbackAsync(ct);
                });
            },
            services: services);

    private static async Task<(string Token, ImmutableArray<QueryRecord> Queries)> RunAsync(ProfiledApp app, string url)
    {
        var response = await app.Client.GetAsync(url, Ct);
        response.EnsureSuccessStatusCode();
        var token = Assert.Single(response.Headers.GetValues(QueryProfilerMiddleware.TokenHeader));
        return (token, (await app.WaitForProfileAsync(token)).Queries);
    }

    private static async Task<(HttpStatusCode Status, JsonElement Analysis)> AnalyzeAsync(ProfiledApp app, string token, QueryRecord query, bool measure = false)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/_profiler/api/profiles/{token}/queries/{query.Id}/analysis{(measure ? "?measure=1" : "")}");
        request.Headers.Add(LocalOnlyFilter.ActionHeader, "1");
        var response = await app.Client.SendAsync(request, Ct);
        return (response.StatusCode, await response.Content.ReadFromJsonAsync<JsonElement>(Ct));
    }

    private static IEnumerable<JsonElement> Steps(JsonElement plan) =>
        plan.GetProperty("steps").EnumerateArray().SelectMany(All);

    private static IEnumerable<JsonElement> All(JsonElement step) =>
        step.TryGetProperty("children", out var children) ? [step, .. children.EnumerateArray().SelectMany(All)] : [step];
}
