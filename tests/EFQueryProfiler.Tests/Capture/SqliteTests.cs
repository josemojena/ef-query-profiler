using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EFQueryProfiler.Analysis;
using EFQueryProfiler.Capture;
using EFQueryProfiler.Storage;
using EFQueryProfiler.Tests.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Samples.Shared.Data;
using Samples.Shared.Lab;

namespace EFQueryProfiler.Tests.Capture;

/// <summary>A second provider: what is read from EF Core's events works, what asks PostgreSQL does not.</summary>
public sealed class SqliteTests : IAsyncLifetime
{
    private readonly string _file = Path.Combine(Path.GetTempPath(), $"ef-query-profiler-{Guid.NewGuid():N}.db");
    private ProfiledApp _app = null!;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public async ValueTask InitializeAsync()
    {
        _app = await ProfiledApp.StartAsync(
            web =>
            {
                web.MapGet("/nplus1", (AppDbContext db, CancellationToken ct) => UserPostsQueries.NPlusOneAsync(db, ct));
                web.MapGet("/page", (AppDbContext db, CancellationToken ct) =>
                    db.Users.OrderBy(u => u.Name).Skip(2).Take(2).Select(u => u.Name).ToListAsync(ct));
                web.MapPost("/users/each", async (AppDbContext db, CancellationToken ct) =>
                {
                    for (var i = 0; i < 6; i++)
                    {
                        db.Users.Add(new User { Name = $"User {i}" });
                        await db.SaveChangesAsync(ct);
                    }
                });
                web.MapPost("/users", async (AppDbContext db, CancellationToken ct) =>
                {
                    db.Users.AddRange(new User { Name = "Frances Allen" }, new User { Name = "John Backus" });
                    return await db.SaveChangesAsync(ct);
                });
            },
            services: services => services.AddDbContext<AppDbContext>(db => db.UseSqlite($"Data Source={_file}")));
        await using var scope = _app.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        await db.Database.EnsureCreatedAsync(Ct);
        foreach (var name in (string[])["Ada Lovelace", "Alan Turing", "Grace Hopper", "Edsger Dijkstra", "Barbara Liskov", "Donald Knuth"])
        {
            var user = new User { Name = name };
            user.Posts.AddRange([new Post { Title = $"{name}'s first" }, new Post { Title = $"{name}'s second" }]);
            db.Users.Add(user);
        }
        await db.SaveChangesAsync(Ct);
    }

    public async ValueTask DisposeAsync()
    {
        await _app.DisposeAsync();
        Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
        File.Delete(_file);
    }

    [Fact]
    public async Task A_loop_is_recorded_with_its_line_and_its_fix_but_not_its_rows()
    {
        var profile = await GetAsync("/nplus1");

        Assert.Equal(7, profile.Queries.Length);
        // SQLite's reader does not say whether the app read to the end, as Npgsql's IsOnRow does.
        Assert.All(profile.Queries, q => Assert.Null(q.Rows));
        var loop = Assert.Single(profile.Warnings, w => w.Kind == WarningKind.NPlusOne);
        Assert.Equal(6, loop.QueryIds.Length);
        Assert.EndsWith("UserPostsQueries.cs", profile.Queries[1].Origin!.Value[0].File);
        var fix = Assert.Single(N1Advisor.Fixes(profile, "").Values);
        Assert.Equal((6, "Post.AuthorId points to User"), (fix.Times, fix.Relation));
    }

    [Fact]
    public async Task Writes_count_their_rows()
    {
        using var response = await _app.Client.PostAsync("/users", null, Ct);
        var profile = await _app.WaitForProfileAsync(Token(response));

        Assert.Equal(2, profile.Queries.Sum(q => q.ChangedRows ?? 0));
    }

    [Fact]
    public async Task A_loop_of_SaveChanges_is_still_one_though_each_sends_the_same_statement()
    {
        using var response = await _app.Client.PostAsync("/users/each", null, Ct);
        var profile = await _app.WaitForProfileAsync(Token(response));

        Assert.Equal(6, Assert.Single(profile.Warnings, w => w.Kind == WarningKind.NPlusOne).QueryIds.Length);
        Assert.Equal(6, profile.Operations.Length);
    }

    [Fact]
    public async Task Only_the_rules_for_every_engine_read_its_SQL_and_no_plan_is_offered()
    {
        var profile = await GetAsync("/page");
        var query = Assert.Single(profile.Queries);

        var findings = await _app.Client.GetFromJsonAsync<JsonElement>($"/_profiler/api/profiles/{profile.Token}/findings", Ct);
        var rules = findings.GetProperty(query.Id).EnumerateArray().Select(f => f.GetProperty("rule").GetString()).ToList();
        Assert.Contains("unstable-order", rules);
        Assert.DoesNotContain(rules, rule => HintRules.All.Single(r => r.Id == rule).Applies != "*");

        Assert.Null(query.Database);
        using var ask = new HttpRequestMessage(HttpMethod.Get, $"/_profiler/api/profiles/{profile.Token}/queries/{query.Id}/analysis");
        ask.Headers.Add("X-Query-Profiler", "1");
        using var answer = await _app.Client.SendAsync(ask, Ct);
        Assert.Equal(HttpStatusCode.Conflict, answer.StatusCode);
        Assert.Empty(SessionAnalyzer.Shapes([profile]));
    }

    [Fact]
    public async Task A_list_whose_rows_are_never_known_is_not_said_to_be_left_half_read()
    {
        var profile = await GetAsync("/nplus1");

        Assert.Empty(HintAnalyzer.Findings(profile));
    }

    private async Task<Profile> GetAsync(string url)
    {
        using var response = await _app.Client.GetAsync(url, Ct);
        response.EnsureSuccessStatusCode();
        return await _app.WaitForProfileAsync(Token(response));
    }

    private static string Token(HttpResponseMessage response) =>
        Assert.Single(response.Headers.GetValues(QueryProfilerMiddleware.TokenHeader));
}
