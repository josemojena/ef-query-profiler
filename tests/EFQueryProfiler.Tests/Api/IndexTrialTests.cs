using System.Collections.Immutable;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using EFQueryProfiler.Analysis;
using EFQueryProfiler.Api;
using EFQueryProfiler.Capture;
using EFQueryProfiler.Storage;
using EFQueryProfiler.Tests.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Samples.Shared.Data;

namespace EFQueryProfiler.Tests.Api;

public sealed class IndexTrialTests(PostgresFixture postgres)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Trying_the_suggested_index_compares_the_plans_and_leaves_no_index_behind()
    {
        await CreateAsync("TrialNotes", 5_000, analyze: true);
        await using var app = await StartAsync("TrialNotes", measure: false, sensitive: false);
        var (token, queries) = await RunAsync(app, "/notes?tag=tag7");

        var (status, trial) = await TryAsync(app, token, queries[0], "IX_TrialNotes_Tag");

        Assert.Equal(HttpStatusCode.OK, status);
        Assert.Equal(("IX_TrialNotes_Tag", true), (trial.GetProperty("index").GetString(), trial.GetProperty("used").GetBoolean()));
        Assert.Equal("CREATE INDEX \"IX_TrialNotes_Tag\" ON \"public\".\"TrialNotes\" (\"Tag\");", trial.GetProperty("sql").GetString());
        Assert.True(trial.GetProperty("after").GetDouble() < trial.GetProperty("before").GetDouble() / 10);
        Assert.Equal("full", Steps(trial.GetProperty("planBefore")).Single(s => s.GetProperty("kind").GetString() == "read").GetProperty("access").GetString());
        // The trial's own name never shows: the plan names the index as the fix does.
        Assert.Contains(Steps(trial.GetProperty("plan")), s => s.TryGetProperty("index", out var used) && used.GetString() == "IX_TrialNotes_Tag");
        Assert.DoesNotContain("ef_query_profiler_trial", trial.GetProperty("plan").GetProperty("raw").GetString());
        Assert.True(trial.GetProperty("upkeep").GetProperty("indexBytes").GetInt64() > 0);
        Assert.Equal(5_000, trial.GetProperty("upkeep").GetProperty("rows").GetDouble());
        Assert.Equal(IndexTrials.MeasuringOff, trial.GetProperty("unmeasured").GetString());
        Assert.False(trial.TryGetProperty("runs", out _));
        Assert.False(trial.TryGetProperty("recounted", out _));
        Assert.Equal(0L, await ScalarAsync("""SELECT count(*) FROM pg_indexes WHERE tablename = 'TrialNotes' AND indexname <> 'TrialNotes_pkey'"""));
        Assert.Equal(0L, await ScalarAsync("""SELECT count(*) FROM pg_class WHERE relname LIKE 'ef_query_profiler_trial%'"""));
    }

    [Fact]
    public async Task Only_an_index_the_analysis_suggests_can_be_tried_and_only_by_the_panel()
    {
        await CreateAsync("TrialGuards", 5_000, analyze: true);
        await using var app = await StartAsync("TrialGuards", measure: false, sensitive: false);
        var (token, queries) = await RunAsync(app, "/notes?tag=tag7");
        var url = $"/_profiler/api/profiles/{token}/queries/{queries[0].Id}/trial";

        var other = await TryAsync(app, token, queries[0], "IX_TrialGuards_Id");
        var sql = await TryAsync(app, token, queries[0], "\"x\"; DROP TABLE \"TrialGuards\"");
        var noHeader = await app.Client.PostAsync(url, JsonContent.Create(new { index = "IX_TrialGuards_Tag" }), Ct);
        using var empty = new HttpRequestMessage(HttpMethod.Post, url) { Content = new StringContent("{}", Encoding.UTF8, "application/json") };
        empty.Headers.Add(LocalOnlyFilter.ActionHeader, "1");
        var noIndex = await app.Client.SendAsync(empty, Ct);

        Assert.Equal((HttpStatusCode.NotFound, "no_such_index"), (other.Status, other.Trial.GetProperty("error").GetString()));
        Assert.Equal(HttpStatusCode.NotFound, sql.Status);
        Assert.Equal(HttpStatusCode.Forbidden, noHeader.StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, noIndex.StatusCode);
        Assert.Equal(1L, await ScalarAsync("""SELECT count(*) FROM pg_tables WHERE tablename = 'TrialGuards'"""));
    }

    [Fact]
    public async Task With_measuring_on_each_side_runs_a_few_times()
    {
        await CreateAsync("TrialTimed", 20_000, analyze: true);
        await using var app = await StartAsync("TrialTimed", measure: true, sensitive: true);
        var (token, queries) = await RunAsync(app, "/notes?tag=tag7");

        var trial = (await TryAsync(app, token, queries[0], "IX_TrialTimed_Tag")).Trial;

        var runs = trial.GetProperty("runs");
        Assert.Equal((3, 3), (runs.GetProperty("before").GetArrayLength(), runs.GetProperty("after").GetArrayLength()));
        Assert.True(runs.GetProperty("afterMs").GetDouble() < runs.GetProperty("beforeMs").GetDouble());
        Assert.False(trial.TryGetProperty("unmeasured", out _));
    }

    [Fact]
    public async Task An_index_that_would_change_nothing_says_so()
    {
        // 300 rows: the analysis notes that no index has the column, and at this size reading every row stays cheaper.
        await CreateAsync("TrialSmall", 300, analyze: true);
        await using var app = await StartAsync("TrialSmall", measure: true, sensitive: true);
        var (token, queries) = await RunAsync(app, "/notes?tag=tag7");

        var trial = (await TryAsync(app, token, queries[0], "IX_TrialSmall_Tag")).Trial;

        Assert.False(trial.GetProperty("used").GetBoolean());
        Assert.True(trial.GetProperty("serves").GetBoolean());
        Assert.Equal(trial.GetProperty("before").GetDouble(), trial.GetProperty("after").GetDouble());
        Assert.Equal("full", Steps(trial.GetProperty("plan")).Single(s => s.GetProperty("kind").GetString() == "read").GetProperty("access").GetString());
    }

    [Fact]
    public async Task Building_the_index_records_the_row_count_of_a_table_never_counted_and_says_so()
    {
        await CreateAsync("TrialUncounted", 3_000, analyze: false);
        await using var app = await StartAsync("TrialUncounted", measure: false, sensitive: true);
        var (token, queries) = await RunAsync(app, "/notes?tag=tag7");
        var analysis = await AnalyzeAsync(app, token, queries[0]);
        var index = analysis.GetProperty("findings").EnumerateArray()
            .Select(f => f.TryGetProperty("fix", out var fix) && fix.TryGetProperty("index", out var name) ? name.GetString() : null)
            .First(name => name is not null)!;

        var trial = (await TryAsync(app, token, queries[0], index)).Trial;

        var recounted = trial.GetProperty("recounted");
        Assert.False(recounted.TryGetProperty("before", out _));
        Assert.Equal(3_000, recounted.GetProperty("after").GetDouble());
        // Asked again after the count, the plan without the index expects as many rows as the one with it.
        double Expected(string plan) => Steps(trial.GetProperty(plan)).First(s => s.GetProperty("kind").GetString() == "read").GetProperty("rows").GetDouble();
        Assert.Equal(Expected("plan"), Expected("planBefore"));
        Assert.Equal(3_000, trial.GetProperty("upkeep").GetProperty("rows").GetDouble());
        // The one trace a rollback cannot undo: the count, as VACUUM would write it. Data and schema are untouched.
        Assert.Equal(3_000.0, Convert.ToDouble(await ScalarAsync("""SELECT reltuples FROM pg_class WHERE relname = 'TrialUncounted'""")));
        Assert.Equal(0L, await ScalarAsync("""SELECT count(*) FROM pg_indexes WHERE tablename = 'TrialUncounted' AND indexname <> 'TrialUncounted_pkey'"""));
        Assert.Equal(3_000L, await ScalarAsync("""SELECT count(*) FROM "TrialUncounted" """));
    }

    // Autovacuum stays on, as in an app: with it off, PostgreSQL 18 does not record the row count
    // while building an index. Its thresholds keep it from analyzing the table during the test.
    private async Task CreateAsync(string table, int rows, bool analyze)
    {
        await using var connection = new NpgsqlConnection(postgres.ConnectionString);
        await connection.OpenAsync(Ct);
        await using var create = new NpgsqlCommand($"""
            CREATE TABLE "{table}" ("Id" int PRIMARY KEY, "Tag" text NOT NULL)
                WITH (autovacuum_analyze_threshold = 2000000000, autovacuum_vacuum_threshold = 2000000000, autovacuum_vacuum_insert_threshold = 2000000000);
            INSERT INTO "{table}" SELECT n, 'tag' || n FROM generate_series(1, {rows}) n;
            {(analyze ? $"ANALYZE \"{table}\";" : "")}
            """, connection);
        await create.ExecuteNonQueryAsync(Ct);
    }

    private async Task<object?> ScalarAsync(string sql)
    {
        await using var connection = new NpgsqlConnection(postgres.ConnectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        return await command.ExecuteScalarAsync(Ct);
    }

    private Task<ProfiledApp> StartAsync(string table, bool measure, bool sensitive)
    {
        // The table's name is the test's own, never a request's.
        var sql = "SELECT n.\"Id\" AS \"Value\" FROM \"" + table + "\" AS n WHERE n.\"Tag\" = @tag";
        return ProfiledApp.StartAsync(
            web => web.MapGet("/notes", (AppDbContext db, string tag, CancellationToken ct) =>
                db.Database.SqlQueryRaw<int>(sql, new NpgsqlParameter("tag", tag)).ToListAsync(ct)),
            services: services =>
            {
                services.Configure<QueryProfilerOptions>(options => options.MeasurePlans = measure);
                services.AddDbContext<AppDbContext>(db =>
                {
                    db.UseNpgsql(postgres.ConnectionString);
                    if (sensitive)
                        db.EnableSensitiveDataLogging();
                });
            });
    }

    private static async Task<(string Token, ImmutableArray<QueryRecord> Queries)> RunAsync(ProfiledApp app, string url)
    {
        var response = await app.Client.GetAsync(url, Ct);
        response.EnsureSuccessStatusCode();
        var token = Assert.Single(response.Headers.GetValues(QueryProfilerMiddleware.TokenHeader));
        return (token, (await app.WaitForProfileAsync(token)).Queries);
    }

    private static async Task<JsonElement> AnalyzeAsync(ProfiledApp app, string token, QueryRecord query)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/_profiler/api/profiles/{token}/queries/{query.Id}/analysis");
        request.Headers.Add(LocalOnlyFilter.ActionHeader, "1");
        var response = await app.Client.SendAsync(request, Ct);
        return await response.Content.ReadFromJsonAsync<JsonElement>(Ct);
    }

    private static async Task<(HttpStatusCode Status, JsonElement Trial)> TryAsync(ProfiledApp app, string token, QueryRecord query, string index)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, $"/_profiler/api/profiles/{token}/queries/{query.Id}/trial")
        {
            Content = JsonContent.Create(new { index }),
        };
        request.Headers.Add(LocalOnlyFilter.ActionHeader, "1");
        var response = await app.Client.SendAsync(request, Ct);
        return (response.StatusCode, await response.Content.ReadFromJsonAsync<JsonElement>(Ct));
    }

    private static IEnumerable<JsonElement> Steps(JsonElement plan) =>
        plan.GetProperty("steps").EnumerateArray().SelectMany(All);

    private static IEnumerable<JsonElement> All(JsonElement step) =>
        step.TryGetProperty("children", out var children) ? [step, .. children.EnumerateArray().SelectMany(All)] : [step];
}
