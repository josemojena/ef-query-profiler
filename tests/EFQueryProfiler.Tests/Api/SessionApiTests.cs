using System.Net;
using System.Net.Http.Json;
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

public sealed class SessionApiTests(PostgresFixture postgres)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_session_ranks_the_indexes_rules_and_tables_by_the_time_observed()
    {
        await CreateAsync("SessionNotes");
        await using var app = await StartAsync("SessionNotes");
        foreach (var url in (string[])["/tag?tag=tag1", "/tag?tag=tag2", "/tag?tag=tag3", "/owner?tag=tag4&owner=4", "/batch"])
            await RunAsync(app, url);

        var (status, session) = await AnalyzeAsync(app);

        Assert.Equal(HttpStatusCode.OK, status);
        // The batch sends two statements together: it has no plan, so it is skipped.
        Assert.Equal((5, 5, 3, 2, 1, 0, "median"), (
            session.GetProperty("requests").GetInt32(),
            session.GetProperty("kinds").GetProperty("api").GetInt32(),
            session.GetProperty("shapes").GetInt32(),
            session.GetProperty("analyzed").GetInt32(),
            session.GetProperty("skipped").GetInt32(),
            session.GetProperty("left").GetInt32(),
            session.GetProperty("sample").GetString()));
        Assert.Equal("postgres", Assert.Single(session.GetProperty("databases").EnumerateArray()).GetProperty("engine").GetString());
        // (Tag, Owner) begins with Tag: one index serves both statements.
        var pick = Assert.Single(session.GetProperty("indexes").EnumerateArray());
        Assert.Equal(("IX_SessionNotes_Tag_Owner", 2, 4), (pick.GetProperty("name").GetString(), pick.GetProperty("shapes").GetArrayLength(), pick.GetProperty("runs").GetInt32()));
        Assert.Equal(["IX_SessionNotes_Tag"], pick.GetProperty("covers").EnumerateArray().Select(c => c.GetString()));
        Assert.Equal(["/owner", "/tag"], pick.GetProperty("routes").EnumerateArray().Select(r => r.GetString()).Order(StringComparer.Ordinal));
        var missing = session.GetProperty("rules").EnumerateArray().Single(r => r.GetProperty("rule").GetString() == "full-scan-missing-index");
        Assert.Equal((2, 4), (missing.GetProperty("shapes").GetInt32(), missing.GetProperty("runs").GetInt32()));
        var table = Assert.Single(session.GetProperty("tables").EnumerateArray());
        Assert.Equal(("SessionNotes", 2, 4, 2), (table.GetProperty("table").GetString(), table.GetProperty("shapes").GetInt32(), table.GetProperty("runs").GetInt32(), table.GetProperty("fullReads").GetInt32()));
        // The key without an index is about the table: a note, once, not an index for these queries.
        var note = Assert.Single(session.GetProperty("notes").EnumerateArray());
        Assert.Equal(("foreign-key-without-index", "table"), (note.GetProperty("rule").GetString(), note.GetProperty("about").GetString()));
        var total = session.GetProperty("indexes")[0].GetProperty("totalMs").GetDouble();
        Assert.Equal(total, table.GetProperty("totalMs").GetDouble());
    }

    [Fact]
    public async Task Only_the_statements_with_the_most_time_are_planned()
    {
        await CreateAsync("SessionMany");
        await using var app = await StartAsync("SessionMany");
        await RunAsync(app, $"/many?count={SessionAnalyzer.MostShapes + 2}");

        var session = (await AnalyzeAsync(app)).Session;

        Assert.Equal((SessionAnalyzer.MostShapes + 2, SessionAnalyzer.MostShapes, 2), (
            session.GetProperty("shapes").GetInt32(),
            session.GetProperty("analyzed").GetInt32(),
            session.GetProperty("left").GetInt32()));
    }

    [Fact]
    public async Task Only_the_panel_can_ask_and_closing_the_request_stops_it()
    {
        await CreateAsync("SessionNone");
        await using var app = await StartAsync("SessionNone");
        var meta = await app.Client.GetFromJsonAsync<JsonElement>("/_profiler/api/meta", Ct);
        var forbidden = await app.Client.GetAsync("/_profiler/api/stats/analysis", Ct);
        var analyzer = app.Services.GetRequiredService<SessionAnalyzer>();
        var profile = await RunAsync(app, "/tag?tag=tag1");

        Assert.True(meta.GetProperty("analysis").GetBoolean());
        Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            analyzer.AnalyzeAsync([profile], new CancellationToken(canceled: true)));
    }

    private async Task CreateAsync(string table)
    {
        await using var connection = new NpgsqlConnection(postgres.ConnectionString);
        await connection.OpenAsync(Ct);
        await using var create = new NpgsqlCommand($"""
            CREATE TABLE "{table}Owners" ("Id" int PRIMARY KEY);
            INSERT INTO "{table}Owners" SELECT n FROM generate_series(0, 49) n;
            CREATE TABLE "{table}" ("Id" int PRIMARY KEY, "Tag" text NOT NULL, "Owner" int NOT NULL REFERENCES "{table}Owners");
            INSERT INTO "{table}" SELECT n, 'tag' || n, n % 50 FROM generate_series(1, 5000) n;
            ANALYZE "{table}";
            """, connection);
        await create.ExecuteNonQueryAsync(Ct);
    }

    private Task<ProfiledApp> StartAsync(string table)
    {
        // The table's name is the test's own, never a request's.
        var from = "SELECT n.\"Id\" AS \"Value\" FROM \"" + table + "\" AS n";
        var byTag = from + " WHERE n.\"Tag\" = @tag";
        var byOwner = from + " WHERE n.\"Tag\" = @tag AND n.\"Owner\" = @owner";
        var batch = from + " WHERE n.\"Id\" = 1; " + from + " WHERE n.\"Id\" = 2";
        // Each alias is another SQL text, so another statement shape.
        var many = Enumerable.Range(0, 100)
            .Select(i => from.Replace("AS n", $"AS n{i}", StringComparison.Ordinal).Replace("n.", $"n{i}.", StringComparison.Ordinal) + $" WHERE n{i}.\"Id\" = 1")
            .ToArray();
        return ProfiledApp.StartAsync(
            web =>
            {
                web.MapGet("/tag", (AppDbContext db, string tag, CancellationToken ct) =>
                    db.Database.SqlQueryRaw<int>(byTag, new NpgsqlParameter("tag", tag)).ToListAsync(ct));
                web.MapGet("/owner", (AppDbContext db, string tag, int owner, CancellationToken ct) =>
                    db.Database.SqlQueryRaw<int>(byOwner, new NpgsqlParameter("tag", tag), new NpgsqlParameter("owner", owner)).ToListAsync(ct));
                web.MapGet("/batch", (AppDbContext db, CancellationToken ct) => db.Database.ExecuteSqlRawAsync(batch, ct));
                web.MapGet("/many", async (AppDbContext db, int count, CancellationToken ct) =>
                {
                    foreach (var sql in many.Take(count))
                        await db.Database.SqlQueryRaw<int>(sql).ToListAsync(ct);
                });
            },
            services: services => services.AddDbContext<AppDbContext>(db => db.UseNpgsql(postgres.ConnectionString)));
    }

    private static async Task<Profile> RunAsync(ProfiledApp app, string url)
    {
        var response = await app.Client.GetAsync(url, Ct);
        response.EnsureSuccessStatusCode();
        return await app.WaitForProfileAsync(Assert.Single(response.Headers.GetValues(QueryProfilerMiddleware.TokenHeader)));
    }

    private static async Task<(HttpStatusCode Status, JsonElement Session)> AnalyzeAsync(ProfiledApp app)
    {
        using var request = new HttpRequestMessage(HttpMethod.Get, "/_profiler/api/stats/analysis");
        request.Headers.Add(LocalOnlyFilter.ActionHeader, "1");
        var response = await app.Client.SendAsync(request, Ct);
        return (response.StatusCode, await response.Content.ReadFromJsonAsync<JsonElement>(Ct));
    }
}
