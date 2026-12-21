using System.Net.Http.Json;
using System.Text.Json;
using EFQueryProfiler.Api;
using EFQueryProfiler.Capture;
using EFQueryProfiler.Tests.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;
using Samples.Shared.Data;

namespace EFQueryProfiler.Tests.Api;

// Stage 16's closing check: one query, two values, two decisions of the planner, each explained.
public sealed class SelectivityTests(PostgresFixture postgres)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_rare_value_asks_for_the_index_and_uses_it_and_a_common_one_is_read_whole_and_says_why()
    {
        var database = await CreateDatabaseAsync();
        await using var app = await ProfiledApp.StartAsync(
            web => web.MapGet("/posts", (AppDbContext db, string title, CancellationToken ct) =>
                db.Posts.Where(p => p.Title == title).Select(p => p.Id).ToListAsync(ct)),
            services: services => services.AddDbContext<AppDbContext>(db => db.UseNpgsql(database).EnableSensitiveDataLogging()));
        var rare = await QueryAsync(app, "rare-7");
        var common = await QueryAsync(app, "common");

        var rareBefore = await AnalyzeAsync(app, rare);
        var commonBefore = await AnalyzeAsync(app, common);
        var missing = Assert.Single(rareBefore.Findings, f => f.GetProperty("rule").GetString() == "full-scan-missing-index");
        var fix = missing.GetProperty("fix");
        await RunAsync(database, fix.GetProperty("sql").GetString() + """ ANALYZE "Posts";""");
        var rareAfter = await AnalyzeAsync(app, rare);
        var commonAfter = await AnalyzeAsync(app, common);

        Assert.Equal("full", rareBefore.Read.GetProperty("access").GetString());
        Assert.Equal("modelBuilder.Entity<Post>()\n    .HasIndex(p => p.Title);", fix.GetProperty("code").GetString());
        Assert.Equal("Add an index on \"Title\" to the Post entity, then add a migration.", fix.GetProperty("text").GetString());
        Assert.Equal("full", commonBefore.Read.GetProperty("access").GetString());
        Assert.DoesNotContain(commonBefore.Findings, f => f.TryGetProperty("fix", out var each) && each.GetProperty("kind").GetString() == "index");

        Assert.Equal("IX_Posts_Title", rareAfter.Read.GetProperty("index").GetString());
        Assert.DoesNotContain(rareAfter.Findings, f => f.GetProperty("rule").GetString()!.StartsWith("full-scan", StringComparison.Ordinal));
        Assert.Equal("full", commonAfter.Read.GetProperty("access").GetString());
        var broad = Assert.Single(commonAfter.Findings, f => f.GetProperty("rule").GetString() == "full-scan-broad-filter");
        Assert.Matches("""^Reads every row of "Posts": about (99|100)% of them match, so its index on "Title" would not save reads\.$""", broad.GetProperty("message").GetString());

        // Asking the database three times over left the profiles as the app made them.
        var profiles = app.History.Snapshot();
        Assert.Equal(2, profiles.Count);
        Assert.All(profiles.SelectMany(p => p.Queries), q => Assert.StartsWith("SELECT p.\"Id\"", q.Sql));
    }

    private async Task<string> CreateDatabaseAsync()
    {
        await RunAsync(postgres.ConnectionString, "CREATE DATABASE selectivity_lab");
        var database = new NpgsqlConnectionStringBuilder(postgres.ConnectionString) { Database = "selectivity_lab" }.ConnectionString;
        await using (var services = new ServiceCollection().AddSampleDatabase(database).BuildServiceProvider())
            await services.MigrateSampleDatabaseAsync(Ct);
        await RunAsync(database, """
            INSERT INTO "Posts" ("Title", "AuthorId") SELECT 'common', 1 FROM generate_series(1, 20000);
            INSERT INTO "Posts" ("Title", "AuthorId") SELECT 'rare-' || n, 1 FROM generate_series(1, 100) n;
            ANALYZE "Posts";
            """);
        return database;
    }

    private static async Task<(string Token, string Id)> QueryAsync(ProfiledApp app, string title)
    {
        var response = await app.Client.GetAsync($"/posts?title={title}", Ct);
        response.EnsureSuccessStatusCode();
        var token = Assert.Single(response.Headers.GetValues(QueryProfilerMiddleware.TokenHeader));
        return (token, Assert.Single((await app.WaitForProfileAsync(token)).Queries).Id);
    }

    private static async Task<(JsonElement Read, JsonElement[] Findings)> AnalyzeAsync(ProfiledApp app, (string Token, string Id) query)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, $"/_profiler/api/profiles/{query.Token}/queries/{query.Id}/analysis");
        request.Headers.Add(LocalOnlyFilter.ActionHeader, "1");
        var analysis = await (await app.Client.SendAsync(request, Ct)).Content.ReadFromJsonAsync<JsonElement>(Ct);
        var read = Steps(analysis.GetProperty("plan").GetProperty("steps")).First(s => s.GetProperty("kind").GetString() == "read");
        return (read, [.. analysis.GetProperty("findings").EnumerateArray()]);
    }

    private static IEnumerable<JsonElement> Steps(JsonElement steps) =>
        steps.EnumerateArray().SelectMany(s => s.TryGetProperty("children", out var children) ? [s, .. Steps(children)] : new[] { s });

    private static async Task RunAsync(string connectionString, string sql)
    {
        await using var connection = new NpgsqlConnection(connectionString);
        await connection.OpenAsync(Ct);
        await using var command = new NpgsqlCommand(sql, connection);
        await command.ExecuteNonQueryAsync(Ct);
    }
}
