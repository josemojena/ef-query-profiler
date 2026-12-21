using System.Collections.Immutable;
using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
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

public sealed class MeasuredPlanTests(PostgresFixture postgres)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Measuring_stays_off_until_the_app_turns_it_on()
    {
        await using var off = await StartAsync(measure: false, sensitive: true);
        await using var on = await StartAsync(measure: true, sensitive: true);
        var (offToken, offQueries) = await RunAsync(off, "/user?name=Alice");
        var (onToken, onQueries) = await RunAsync(on, "/user?name=Alice");

        var refused = (await AnalyzeAsync(off, offToken, offQueries[0], measure: true)).Analysis;
        var offProfile = await off.Client.GetFromJsonAsync<JsonElement>($"/_profiler/api/profiles/{offToken}", Ct);
        var onProfile = await on.Client.GetFromJsonAsync<JsonElement>($"/_profiler/api/profiles/{onToken}", Ct);

        Assert.False(offProfile.GetProperty("queries")[0].GetProperty("database").GetProperty("measurable").GetBoolean());
        Assert.True(onProfile.GetProperty("queries")[0].GetProperty("database").GetProperty("measurable").GetBoolean());
        Assert.Equal("not_measurable", refused.GetProperty("noPlan").GetProperty("problem").GetString());
        Assert.Contains("MeasurePlans", refused.GetProperty("noPlan").GetProperty("message").GetString());
        Assert.False(refused.TryGetProperty("plan", out _));
    }

    [Fact]
    public async Task A_measured_read_runs_with_its_values_and_reports_what_happened()
    {
        await using (var setup = new NpgsqlConnection(postgres.ConnectionString))
        {
            await setup.OpenAsync(Ct);
            await using var create = new NpgsqlCommand("""
                CREATE TABLE "MeasuredNotes" ("Id" int PRIMARY KEY, "Tag" text NOT NULL);
                INSERT INTO "MeasuredNotes" SELECT n, 'tag' || n FROM generate_series(1, 5000) n;
                ANALYZE "MeasuredNotes";
                """, setup);
            await create.ExecuteNonQueryAsync(Ct);
        }
        await using var app = await StartAsync(measure: true, sensitive: true);
        var (token, queries) = await RunAsync(app, "/notes?tag=tag7");

        var (status, analysis) = await AnalyzeAsync(app, token, queries[0], measure: true);

        Assert.Equal(HttpStatusCode.OK, status);
        var plan = analysis.GetProperty("plan");
        Assert.True(plan.GetProperty("measured").GetBoolean());
        Assert.True(plan.GetProperty("timing").GetProperty("executionMs").GetDouble() > 0);
        var scan = Steps(plan).Single(s => s.GetProperty("kind").GetString() == "read");
        var measured = scan.GetProperty("measured");
        Assert.Equal((1, 1, 4_999), (measured.GetProperty("rows").GetInt32(), measured.GetProperty("loops").GetInt32(), measured.GetProperty("removedByFilter").GetInt32()));
        Assert.Contains("'tag7'", scan.GetProperty("filter").GetString());
        var thrown = analysis.GetProperty("findings").EnumerateArray().Single(f => f.GetProperty("rule").GetString() == "rows-thrown-away");
        Assert.Equal("Read 4,999 rows of \"MeasuredNotes\" only to throw them away, keeping 1.", thrown.GetProperty("message").GetString());
    }

    [Theory]
    [InlineData("/user?name=Alice", false, "EnableSensitiveDataLogging()")]
    [InlineData("/rename", true, "Only reads are run")]
    [InlineData("/lock", true, "A locking read")]
    public async Task Only_a_read_with_the_values_the_app_sent_is_run_to_measure_it(string url, bool sensitive, string reason)
    {
        await using var app = await StartAsync(measure: true, sensitive);
        var (token, queries) = await RunAsync(app, url);
        var query = queries.First(q => !q.Sql.StartsWith("SAVEPOINT", StringComparison.Ordinal));

        var analysis = (await AnalyzeAsync(app, token, query, measure: true)).Analysis;

        Assert.Equal("not_measurable", analysis.GetProperty("noPlan").GetProperty("problem").GetString());
        Assert.Contains(reason, analysis.GetProperty("noPlan").GetProperty("message").GetString());
    }

    [Fact]
    public async Task A_measured_read_cannot_write_even_through_a_function()
    {
        await using (var setup = new NpgsqlConnection(postgres.ConnectionString))
        {
            await setup.OpenAsync(Ct);
            await using var create = new NpgsqlCommand("""CREATE SEQUENCE "MeasuredSequence";""", setup);
            await create.ExecuteNonQueryAsync(Ct);
        }
        await using var app = await StartAsync(measure: true, sensitive: true);
        var (token, queries) = await RunAsync(app, "/next");

        var (status, analysis) = await AnalyzeAsync(app, token, queries[0], measure: true);

        Assert.Equal(HttpStatusCode.UnprocessableEntity, status);
        Assert.Contains("read-only transaction", analysis.GetProperty("message").GetString());
        await using var check = new NpgsqlConnection(postgres.ConnectionString);
        await check.OpenAsync(Ct);
        await using var last = new NpgsqlCommand("""SELECT last_value FROM "MeasuredSequence";""", check);
        Assert.Equal(1L, await last.ExecuteScalarAsync(Ct));
    }

    private Task<ProfiledApp> StartAsync(bool measure, bool sensitive) =>
        ProfiledApp.StartAsync(
            web =>
            {
                web.MapGet("/user", (AppDbContext db, string name, CancellationToken ct) => db.Users.Where(u => u.Name == name).ToListAsync(ct));
                web.MapGet("/notes", (AppDbContext db, string tag, CancellationToken ct) =>
                    db.Database.SqlQuery<int>($"SELECT n.\"Id\" AS \"Value\" FROM \"MeasuredNotes\" AS n WHERE n.\"Tag\" = {tag}").ToListAsync(ct));
                web.MapGet("/lock", async (AppDbContext db, CancellationToken ct) =>
                {
                    await using var transaction = await db.Database.BeginTransactionAsync(ct);
                    await db.Database.SqlQuery<int>($"SELECT u.\"Id\" AS \"Value\" FROM \"Users\" AS u WHERE u.\"Id\" = {1} FOR UPDATE").ToListAsync(ct);
                    await transaction.RollbackAsync(ct);
                });
                web.MapGet("/rename", async (AppDbContext db, CancellationToken ct) =>
                {
                    await using var transaction = await db.Database.BeginTransactionAsync(ct);
                    await db.Users.Where(u => u.Id == 1).ExecuteUpdateAsync(set => set.SetProperty(u => u.Name, "renamed"), ct);
                    await transaction.RollbackAsync(ct);
                });
                web.MapGet("/next", (AppDbContext db, CancellationToken ct) =>
                    db.Database.SqlQuery<long>($"SELECT nextval('\"MeasuredSequence\"') AS \"Value\"").ToListAsync(ct));
            },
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

    private static async Task<(string Token, ImmutableArray<QueryRecord> Queries)> RunAsync(ProfiledApp app, string url)
    {
        var response = await app.Client.GetAsync(url, Ct);
        response.EnsureSuccessStatusCode();
        var token = Assert.Single(response.Headers.GetValues(QueryProfilerMiddleware.TokenHeader));
        return (token, (await app.WaitForProfileAsync(token)).Queries);
    }

    private static async Task<(HttpStatusCode Status, JsonElement Analysis)> AnalyzeAsync(ProfiledApp app, string token, QueryRecord query, bool measure)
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
