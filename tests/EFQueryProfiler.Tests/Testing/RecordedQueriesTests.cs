using EFQueryProfiler.Capture;
using EFQueryProfiler.Storage;
using EFQueryProfiler.Testing;
using EFQueryProfiler.Tests.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Samples.Shared.Data;

namespace EFQueryProfiler.Tests.Testing;

public sealed class RecordedQueriesTests(WebApplicationFactory<Program> factory, PostgresFixture postgres)
    : IClassFixture<WebApplicationFactory<Program>>
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_loop_fails_both_checks_and_the_message_says_where_it_is_and_how_to_fix_it()
    {
        await using var app = factory.WithDatabase(postgres);
        using var response = await app.CreateClient().GetAsync("/lab/nplus1", Ct);

        var queries = await app.Services.QueriesOfAsync(response, Ct);

        Assert.Equal((7, 7), (queries.Count, queries.Queries.Count));
        Assert.Equal((2, "samples/Shared/Lab/UserPostsQueries.cs:18"), (queries.Queries[1].Rows, queries.Queries[1].Source));
        var limit = Assert.Throws<QueryLimitException>(() => queries.ShouldRunAtMost(1)).Message;
        Assert.StartsWith("GET /lab/nplus1 ran 7 queries, and the limit is 1:\n\n  1 × Users.ToListAsync", limit);
        var repeat = Assert.Throws<QueryLimitException>(() => queries.ShouldNotRepeat()).Message;
        Assert.Equal("""
            GET /lab/nplus1 ran the same statement more than once:

              6 × Posts.ToListAsync  samples/Shared/Lab/UserPostsQueries.cs:18
                  SELECT p."Title" FROM "Posts" AS p WHERE p."AuthorId" = @user_Id ORDER BY p."Id"
                  → projection: 1 query instead of 7
            """, repeat);
    }

    [Fact]
    public async Task One_query_passes_both()
    {
        await using var app = factory.WithDatabase(postgres);
        using var response = await app.CreateClient().GetAsync("/lab/fixed", Ct);

        (await app.Services.QueriesOfAsync(response, Ct)).ShouldRunAtMost(1).ShouldNotRepeat();
    }

    [Fact]
    public async Task A_loop_over_two_rows_is_a_repeat_though_the_panel_would_not_warn()
    {
        await using var app = await StartAsync(async (db, ct) =>
        {
            foreach (var user in await db.Users.OrderBy(u => u.Id).Take(2).ToListAsync(ct))
                await db.Posts.Where(p => p.AuthorId == user.Id).ToListAsync(ct);
        });

        var queries = await QueriesAsync(app);

        Assert.Empty(Assert.Single(app.History.Snapshot(), p => p.Request.Url == "/work").Warnings);
        Assert.Contains("  2 × Posts.ToListAsync", Assert.Throws<QueryLimitException>(() => queries.ShouldNotRepeat()).Message);
        queries.ShouldNotRepeat(moreThan: 2);
    }

    [Fact]
    public async Task The_same_question_twice_is_told_apart_from_a_loop()
    {
        await using var app = await StartAsync(async (db, ct) =>
        {
            for (var i = 0; i < 2; i++)
                await db.Users.AsNoTracking().SingleAsync(u => u.Id == 1, ct);
        });

        var message = Assert.Throws<QueryLimitException>(() => QueriesAsync(app).Result.ShouldNotRepeat()).Message;

        Assert.EndsWith("→ the same values every time: run it once and keep the result", message);
    }

    [Fact]
    public async Task Requests_at_the_same_time_keep_their_queries_apart()
    {
        await using var app = factory.WithDatabase(postgres);
        var client = app.CreateClient();

        var counts = await Task.WhenAll(Enumerable.Range(0, 40).Select(async i =>
        {
            using var response = await client.GetAsync(i % 2 == 0 ? "/lab/nplus1" : "/lab/contains", Ct);
            return (await app.Services.QueriesOfAsync(response, Ct)).Count;
        }));

        Assert.Equal(Enumerable.Range(0, 40).Select(i => i % 2 == 0 ? 7 : 2), counts);
    }

    [Fact]
    public async Task Queries_past_the_kept_ones_still_count()
    {
        await using var app = await StartAsync(async (db, ct) =>
        {
            for (var i = 0; i < 5; i++)
                await db.Users.CountAsync(ct);
        }, services => services.AddSingleton(new ProfileLimits { QueriesPerProfile = 2 }));

        var queries = await QueriesAsync(app);

        Assert.Equal((5, 2), (queries.Count, queries.Queries.Count));
        Assert.Throws<QueryLimitException>(() => queries.ShouldRunAtMost(4));
    }

    [Fact]
    public async Task A_request_still_running_is_waited_for()
    {
        var headersRead = new TaskCompletionSource();
        await using var app = await StartAsync(async (db, ct) =>
        {
            await headersRead.Task.WaitAsync(ct);
            await db.Users.CountAsync(ct);
        }, stream: true);
        using var response = await app.Client.GetAsync("/work", HttpCompletionOption.ResponseHeadersRead, Ct);

        var queries = app.Services.QueriesOfAsync(response, Ct);
        Assert.False(queries.IsCompleted);
        headersRead.SetResult();

        Assert.Equal(1, (await queries).Count);
    }

    [Fact]
    public async Task A_request_nobody_recorded_fails_instead_of_passing_with_no_queries()
    {
        await using var production = await StartAsync((_, _) => Task.CompletedTask, environment: "Production");
        using var unrecorded = await production.Client.GetAsync("/work", Ct);
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => production.Services.QueriesOfAsync(unrecorded, Ct));
        Assert.Contains("run in the Development environment", error.Message);

        await using var first = await StartAsync((_, _) => Task.CompletedTask);
        await using var second = await StartAsync((_, _) => Task.CompletedTask);
        using var elsewhere = await first.Client.GetAsync("/work", Ct);
        error = await Assert.ThrowsAsync<InvalidOperationException>(() => second.Services.QueriesOfAsync(elsewhere, Ct));
        Assert.Contains("Another app answered it", error.Message);
    }

    [Fact]
    public async Task One_SaveChanges_is_no_repeat_even_where_the_provider_sends_each_row_on_its_own()
    {
        var file = Path.Combine(Path.GetTempPath(), $"ef-query-profiler-{Guid.NewGuid():N}.db");
        try
        {
            await using var app = await StartAsync(async (db, ct) =>
            {
                await db.Database.EnsureCreatedAsync(ct);
                db.Users.AddRange(Enumerable.Range(0, 6).Select(i => new User { Name = $"User {i}" }));
                await db.SaveChangesAsync(ct);
            }, sqlite: file);

            var queries = await QueriesAsync(app);

            Assert.Equal(6, queries.Queries.Count(q => q.Sql.StartsWith("INSERT", StringComparison.Ordinal)));
            queries.ShouldNotRepeat();
            Assert.Empty(Assert.Single(app.History.Snapshot(), p => p.Request.Url == "/work").Warnings);
        }
        finally
        {
            Microsoft.Data.Sqlite.SqliteConnection.ClearAllPools();
            File.Delete(file);
        }
    }

    private async Task<ProfiledApp> StartAsync(
        Func<AppDbContext, CancellationToken, Task> work,
        Action<IServiceCollection>? services = null,
        string environment = "Development",
        string? sqlite = null,
        bool stream = false) =>
        await ProfiledApp.StartAsync(
            web => web.MapGet("/work", async (AppDbContext db, HttpResponse response, CancellationToken ct) =>
            {
                if (stream)
                    await response.Body.FlushAsync(ct);
                await work(db, ct);
            }),
            environment,
            services: all =>
            {
                all.AddDbContext<AppDbContext>(db => _ = sqlite is null ? db.UseNpgsql(postgres.ConnectionString) : db.UseSqlite($"Data Source={sqlite}"));
                // A busy machine makes any query slow, and that warning is not what these tests are about.
                all.Configure<QueryProfilerOptions>(options => options.SlowQueryMs = 60_000);
                services?.Invoke(all);
            });

    private static async Task<RecordedQueries> QueriesAsync(ProfiledApp app)
    {
        using var response = await app.Client.GetAsync("/work", Ct);
        response.EnsureSuccessStatusCode();
        return await app.Services.QueriesOfAsync(response, Ct);
    }
}
