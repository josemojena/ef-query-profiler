using EFQueryProfiler.Capture;
using EFQueryProfiler.Storage;
using EFQueryProfiler.Tests.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Samples.Shared.Data;
using Samples.Shared.Lab;

namespace EFQueryProfiler.Tests.Capture;

public sealed class OperationTests(PostgresFixture postgres)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Each_call_into_EF_Core_is_an_operation_named_after_its_table_and_method()
    {
        await using var app = await StartAsync(web => web.MapGet("/calls", async (AppDbContext db, CancellationToken ct) =>
        {
            await db.Users.AsNoTracking().ToListAsync(ct);
            await db.Users.CountAsync(ct);
            await db.Posts.AsNoTracking().FirstOrDefaultAsync(ct);
            _ = db.Users.AsNoTracking().ToList();
            foreach (var _ in db.Posts.AsNoTracking()) { }
            await foreach (var _ in db.Users.AsNoTracking().AsAsyncEnumerable().WithCancellation(ct)) { }
            await db.Users.FindAsync([int.MaxValue], ct);
            // Rolled back, so tests reading the same users in parallel never see it.
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            db.Users.Add(new User { Name = "Operation test" });
            await db.SaveChangesAsync(ct);
            await db.Users.Where(u => u.Name == "Operation test").ExecuteDeleteAsync(ct);
        }));

        var profile = await GetProfileAsync(app, "/calls");

        Assert.Equal(
            [
                "Users.ToListAsync", "Users.CountAsync", "Posts.FirstOrDefaultAsync", "Users.ToList", "Posts.foreach",
                "Users.await foreach", "Users.FindAsync", "SaveChangesAsync", "Users.ExecuteDeleteAsync",
            ],
            profile.Operations.Select(Label));
        Assert.All(profile.Operations, op => Assert.Single(op.QueryIds));
        Assert.All(profile.Operations, op => Assert.Equal("tests/EFQueryProfiler.Tests/Capture/OperationTests.cs", Assert.Single(op.Origin!.Value).File));
        Assert.Equal(profile.Operations.Select(op => op.Id), profile.Queries.Select(q => q.OpId));
        Assert.Equal(9, profile.Summary.OperationCount);
    }

    [Fact]
    public async Task A_split_query_is_one_operation_with_both_commands()
    {
        await using var app = await StartAsync(web =>
            web.MapGet("/split", (AppDbContext db, CancellationToken ct) => UserPostsQueries.SplitQueryAsync(db, ct)));

        var profile = await GetProfileAsync(app, "/split");

        var operation = Assert.Single(profile.Operations);
        Assert.Equal("Users.ToListAsync", Label(operation));
        Assert.Equal(["q_1", "q_2"], operation.QueryIds);
        Assert.Equal(profile.Queries[0].StartMs, operation.StartMs);
        var last = profile.Queries[1];
        Assert.True(operation.DurationMs >= last.StartMs + last.DurationMs - operation.StartMs - 0.02);
    }

    [Fact]
    public async Task A_named_scope_groups_its_queries_and_scopes_nest()
    {
        await using var app = await StartAsync(web => web.MapGet("/scoped", async (AppDbContext db, CancellationToken ct) =>
        {
            using (QueryProfiler.BeginOperation("Users.List"))
            {
                await db.Users.CountAsync(ct);
                using (QueryProfiler.BeginOperation("Users.Page"))
                    await db.Users.AsNoTracking().Take(2).ToListAsync(ct);
                await db.Posts.CountAsync(ct);
            }
            await db.Posts.CountAsync(ct);
        }));

        var profile = await GetProfileAsync(app, "/scoped");

        Assert.Equal(["Users.List", "Users.Page", "Posts.CountAsync"], profile.Operations.Select(Label));
        Assert.Equal(["op_1", "op_2", "op_1", "op_3"], profile.Queries.Select(q => q.OpId));
        Assert.Null(profile.Operations[0].Model);
    }

    [Fact]
    public async Task Without_stacks_the_operation_is_unknown_rather_than_guessed()
    {
        await using var app = await StartAsync(web => web.MapGet("/blind", async (AppDbContext db, CancellationToken ct) =>
        {
            await db.Users.CountAsync(ct);
            await UserPostsQueries.SplitQueryAsync(db, ct);
        }), captureStacks: false);

        var profile = await GetProfileAsync(app, "/blind");

        Assert.Empty(profile.Operations);
        Assert.All(profile.Queries, q => Assert.Null(q.OpId));
    }

    [Fact]
    public void A_command_without_a_stack_joins_its_connection_s_call_until_EF_Core_closes_the_connection()
    {
        var recorder = Recorders.Create();
        var (first, second) = (Guid.NewGuid(), Guid.NewGuid());
        var site = new CallSite(new OriginFrame("src/Users.cs", 12, null, null), "ToListAsync");

        recorder.Begin(Guid.NewGuid(), "SELECT * FROM \"Users\"", first, site);
        recorder.Begin(Guid.NewGuid(), "SELECT * FROM \"Posts\"", second);
        recorder.Begin(Guid.NewGuid(), "SELECT * FROM \"Posts\"", first);
        recorder.ConnectionClosed(first);
        recorder.Begin(Guid.NewGuid(), "SELECT * FROM \"Posts\"", first);
        var profile = recorder.Complete(new DefaultHttpContext(), ProfileOutcome.Completed);

        Assert.Equal(["op_1", null, "op_1", null], profile.Queries.Select(q => q.OpId));
        Assert.Equal(["q_1", "q_3"], Assert.Single(profile.Operations).QueryIds);
    }

    [Fact]
    public void An_opened_connection_hands_its_call_to_the_command_it_opened_for()
    {
        var recorder = Recorders.Create();
        var connection = Guid.NewGuid();

        recorder.ConnectionOpening(connection, new CallSite(new OriginFrame("src/Users.cs", 12, null, null), "CountAsync"));
        recorder.Begin(Guid.NewGuid(), "SELECT count(*)::int FROM \"Users\"", connection);
        var profile = recorder.Complete(new DefaultHttpContext(), ProfileOutcome.Completed);

        Assert.Equal("CountAsync", Assert.Single(profile.Operations).Action);
        Assert.Equal(12, Assert.Single(profile.Queries[0].Origin!.Value).Line);
    }

    [Fact]
    public void A_connection_opened_by_BeginTransaction_hands_no_call_to_the_next_command()
    {
        var recorder = Recorders.Create();
        var connection = Guid.NewGuid();

        recorder.ConnectionOpening(connection, new CallSite(new OriginFrame("src/Users.cs", 12, null, null), "BeginTransactionAsync", OnDatabase: true));
        recorder.Begin(Guid.NewGuid(), "SELECT count(*)::int FROM \"Users\"", connection);
        var profile = recorder.Complete(new DefaultHttpContext(), ProfileOutcome.Completed);

        Assert.Empty(profile.Operations);
        Assert.Null(profile.Queries[0].Origin);
    }

    [Fact]
    public void Every_batch_of_one_SaveChanges_is_part_of_the_call_the_app_made()
    {
        var recorder = Recorders.Create();
        var connection = Guid.NewGuid();
        using var db = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql("Host=unused").Options);

        recorder.SaveChangesStarting(db, new CallSite(new OriginFrame("src/Users.cs", 30, null, null), "SaveChangesAsync"));
        foreach (var _ in Enumerable.Range(0, 2))
            recorder.BeginCommand(
                Guid.NewGuid(), CommandText.Capture("INSERT INTO \"Users\" (\"Name\") VALUES (@p0)", "", [], false, 1_000),
                DbCommandMethod.ExecuteReader, CommandSource.SaveChanges, connection, context: db);
        var profile = recorder.Complete(new DefaultHttpContext(), ProfileOutcome.Completed);

        var operation = Assert.Single(profile.Operations);
        Assert.Equal(("SaveChangesAsync", 30), (operation.Action, operation.Origin!.Value[0].Line));
        Assert.Equal(["q_1", "q_2"], operation.QueryIds);
    }

    [Fact]
    public void A_scope_needs_a_name()
    {
        Assert.Throws<ArgumentException>(() => QueryProfiler.BeginOperation(" "));
    }

    private static string Label(OperationRecord op) => op.Model is null ? op.Action : $"{op.Model}.{op.Action}";

    private Task<ProfiledApp> StartAsync(Action<WebApplication> map, bool captureStacks = true) =>
        ProfiledApp.StartAsync(map, services: services =>
        {
            services.AddDbContext<AppDbContext>(db => db.UseNpgsql(postgres.ConnectionString));
            services.Configure<QueryProfilerOptions>(options => options.CaptureOrigin = captureStacks);
        });

    private static async Task<Profile> GetProfileAsync(ProfiledApp app, string path)
    {
        var response = await app.Client.GetAsync(path, Ct);
        response.EnsureSuccessStatusCode();
        return await app.WaitForProfileAsync(Assert.Single(response.Headers.GetValues(QueryProfilerMiddleware.TokenHeader)));
    }
}
