using EFQueryProfiler.Analysis;
using EFQueryProfiler.Capture;
using EFQueryProfiler.Storage;
using EFQueryProfiler.Tests.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using Samples.Shared.Data;

namespace EFQueryProfiler.Tests.Capture;

public sealed class RowsTests(PostgresFixture postgres)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Queries_read_to_the_end_count_the_rows_the_database_sent_and_writes_count_the_rows_they_changed()
    {
        await using var app = await StartAsync(web => web.MapGet("/rows", async (AppDbContext db, CancellationToken ct) =>
        {
            await db.Users.OrderBy(u => u.Id).Take(4).ToListAsync(ct);
            await db.Users.Where(u => u.Id < 0).ToListAsync(ct);
            await db.Users.OrderBy(u => u.Id).FirstOrDefaultAsync(ct);
            await db.Users.CountAsync(ct);
            await db.Users.OrderBy(u => u.Id).Take(2).Include(u => u.Posts).ToListAsync(ct);
            // Rolled back, so tests reading the same users in parallel never see these.
            await using var transaction = await db.Database.BeginTransactionAsync(ct);
            db.Users.AddRange(new User { Name = "Rows test" }, new User { Name = "Rows test" }, new User { Name = "Rows test" });
            await db.SaveChangesAsync(ct);
            await db.Users.Where(u => u.Name == "Rows test").ExecuteUpdateAsync(s => s.SetProperty(u => u.Name, "Rows test 2"), ct);
            await db.Users.Where(u => u.Name == "Rows test 2").ExecuteDeleteAsync(ct);
        }));

        var queries = (await GetProfileAsync(app, "/rows")).Queries;

        Assert.Equal([4, 0, 1, 1, 4, null, null, null], queries.Select(q => q.Rows));
        Assert.Equal([null, null, null, null, null, 3, 3, 3], queries.Select(q => q.ChangedRows));
    }

    [Fact]
    public async Task Rows_EF_Core_copies_first_are_unknown_and_not_blamed_on_the_app()
    {
        await using var app = await StartAsync(web => web.MapGet("/split", async (AppDbContext db, CancellationToken ct) =>
            (await db.Users.OrderBy(u => u.Id).Include(u => u.Posts).AsSplitQuery().ToListAsync(ct)).Count));

        var profile = await GetProfileAsync(app, "/split");

        Assert.Equal(2, profile.Queries.Length);
        Assert.All(profile.Queries, q => Assert.Equal((null, true), (q.Rows, q.Buffered)));
        Assert.Empty(HintAnalyzer.Findings(profile));
    }

    [Fact]
    public async Task Rows_are_unknown_when_the_app_stops_reading_early()
    {
        await using var app = await StartAsync(web => web.MapGet("/early", async (AppDbContext db, CancellationToken ct) =>
        {
            await foreach (var _ in db.Users.AsAsyncEnumerable().WithCancellation(ct))
                break;
            try
            {
                await foreach (var _ in db.Users.AsAsyncEnumerable().WithCancellation(ct))
                    throw new InvalidOperationException("The app gave up.");
            }
            catch (InvalidOperationException)
            {
            }
        }));

        var queries = (await GetProfileAsync(app, "/early")).Queries;

        Assert.All(queries, q => Assert.Null(q.Rows));
        Assert.All(queries, q => Assert.Equal(QueryOutcome.Completed, q.Outcome));
    }

    [Fact]
    public async Task A_query_that_fails_or_is_cancelled_while_its_rows_are_read_is_not_reported_as_completed()
    {
        await using var app = await StartAsync(web => web.MapGet("/broken", async (AppDbContext db, CancellationToken ct) =>
        {
            try
            {
                await db.Database.SqlQueryRaw<int>("SELECT 10 / (3 - i) AS \"Value\" FROM generate_series(1, 5) i").ToListAsync(ct);
            }
            catch (Npgsql.PostgresException)
            {
            }
            using var cancel = CancellationTokenSource.CreateLinkedTokenSource(ct);
            try
            {
                // Each row waits and fills PostgreSQL's send buffer, so the query is still running when the app cancels.
                const string Slow = "SELECT repeat('x', 9000) || i AS \"Value\" FROM generate_series(1, 100) i, LATERAL pg_sleep(0.05 + i * 0)";
                var read = 0;
                await foreach (var _ in db.Database.SqlQueryRaw<string>(Slow).AsAsyncEnumerable().WithCancellation(cancel.Token))
                    if (++read == 2)
                        await cancel.CancelAsync();
            }
            catch (OperationCanceledException)
            {
            }
        }));

        var profile = await GetProfileAsync(app, "/broken");

        Assert.Equal([QueryOutcome.Failed, QueryOutcome.Cancelled], profile.Queries.Select(q => q.Outcome));
        Assert.Equal(new RecordError("PostgresException", "22012"), profile.Queries[0].Error);
        Assert.All(profile.Queries, q => Assert.Null(q.Rows));
        Assert.Equal(1, profile.Summary.ErrorCount);
    }

    [Fact]
    public void A_failure_EF_Core_reports_twice_does_not_fall_on_a_reader_still_open_around_it()
    {
        var recorder = Recorders.Create();
        var (outer, inner) = (Guid.NewGuid(), Guid.NewGuid());
        var failure = new InvalidOperationException();

        recorder.Begin(outer, "SELECT * FROM \"Users\"");
        recorder.ReaderOpened(outer, typeof(AppDbContext));
        recorder.Begin(inner, "SELECT * FROM \"Posts\"");
        recorder.FailedToExecute(DbCommandMethod.ExecuteReader, CommandSource.LinqQuery, failure);
        recorder.ReadingStopped(typeof(AppDbContext), QueryOutcome.Failed, failure);
        recorder.FailedToExecute(DbCommandMethod.ExecuteReader, CommandSource.LinqQuery, null);
        recorder.ReadingStopped(typeof(AppDbContext), QueryOutcome.Cancelled, null);
        recorder.ReaderClosed(outer, new ReaderEnd(7, -1, false));

        Assert.Equal(6, Complete(recorder)[0].Rows);
    }

    [Fact]
    public void With_several_readers_open_a_read_failure_leaves_all_their_rows_unknown()
    {
        var recorder = Recorders.Create();
        var (first, second) = (Guid.NewGuid(), Guid.NewGuid());

        foreach (var id in (Guid[])[first, second])
        {
            recorder.Begin(id, "SELECT * FROM \"Users\"");
            recorder.ReaderOpened(id, typeof(AppDbContext));
        }
        recorder.ReadingStopped(typeof(AppDbContext), QueryOutcome.Failed, new InvalidOperationException());
        recorder.ReaderClosed(first, new ReaderEnd(7, -1, false));
        recorder.ReaderClosed(second, new ReaderEnd(3, -1, false));

        var queries = Complete(recorder);
        Assert.All(queries, q => Assert.Null(q.Rows));
        Assert.All(queries, q => Assert.Null(q.Error));
    }

    [Theory]
    [InlineData(7, -1, false, 6, null)]
    [InlineData(1, -1, false, 0, null)]
    [InlineData(2, -1, true, null, null)]
    [InlineData(7, -1, null, null, null)]
    [InlineData(3, 3, false, null, 3)]
    [InlineData(0, -1, false, null, null)]
    public void A_reader_s_end_gives_rows_only_when_it_shows_the_last_row_was_read(int readCount, int recordsAffected, bool? onRow, int? rows, int? changedRows)
    {
        var end = new ReaderEnd(readCount, recordsAffected, onRow);

        Assert.Equal((rows, changedRows), (end.Rows, end.ChangedRows));
    }

    private static System.Collections.Immutable.ImmutableArray<QueryRecord> Complete(ProfileRecorder recorder) =>
        recorder.Complete(new DefaultHttpContext(), ProfileOutcome.Completed).Queries;

    private Task<ProfiledApp> StartAsync(Action<WebApplication> map) =>
        ProfiledApp.StartAsync(map, services: services => services.AddDbContext<AppDbContext>(db => db.UseNpgsql(postgres.ConnectionString)));

    private static async Task<Profile> GetProfileAsync(ProfiledApp app, string path)
    {
        var response = await app.Client.GetAsync(path, Ct);
        response.EnsureSuccessStatusCode();
        return await app.WaitForProfileAsync(Assert.Single(response.Headers.GetValues(QueryProfilerMiddleware.TokenHeader)));
    }
}
