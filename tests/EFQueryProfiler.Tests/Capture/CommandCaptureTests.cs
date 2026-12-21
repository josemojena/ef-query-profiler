using System.Diagnostics;
using EFQueryProfiler.Capture;
using EFQueryProfiler.Storage;
using EFQueryProfiler.Tests.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Npgsql;
using Samples.Shared.Data;
using Samples.Shared.Lab;

namespace EFQueryProfiler.Tests.Capture;

public sealed class CommandCaptureTests(PostgresFixture postgres)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    public enum Registration
    {
        Scoped,
        Pooled,
        Factory,
        PooledFactory,
    }

    [Theory]
    [InlineData(Registration.Scoped)]
    [InlineData(Registration.Pooled)]
    [InlineData(Registration.Factory)]
    [InlineData(Registration.PooledFactory)]
    public async Task The_loop_and_the_projection_are_told_apart_however_the_context_is_registered(Registration registration)
    {
        await using var app = await StartAsync(registration, web =>
        {
            web.MapGet("/nplus1", (AppDbContext db, CancellationToken ct) => UserPostsQueries.NPlusOneAsync(db, ct));
            web.MapGet("/fixed", (AppDbContext db, CancellationToken ct) => UserPostsQueries.ProjectionAsync(db, ct));
        });

        Assert.Equal(7, (await GetProfileAsync(app, "/nplus1")).Queries.Length);
        Assert.Single((await GetProfileAsync(app, "/fixed")).Queries);
    }

    [Theory]
    [InlineData(Registration.Scoped)]
    [InlineData(Registration.Pooled)]
    [InlineData(Registration.Factory)]
    [InlineData(Registration.PooledFactory)]
    public async Task Concurrent_requests_never_mix_their_commands(Registration registration)
    {
        await using var app = await StartAsync(registration, web =>
            web.MapGet("/tagged/{id:int}", async (int id, AppDbContext db, CancellationToken ct) =>
            {
                for (var i = 0; i < 3; i++)
                {
                    await Task.Delay(Random.Shared.Next(1, 10), ct);
                    await db.Users.TagWith($"request {id};").CountAsync(ct);
                }
            }),
            sensitiveDataLogging: true);

        await Task.WhenAll(Enumerable.Range(1, 20).Select(async id =>
        {
            var profile = await GetProfileAsync(app, $"/tagged/{id}");
            Assert.Equal(3, profile.Queries.Length);
            Assert.All(profile.Queries, c => Assert.Contains($"request {id};", c.Sql));
        }));
    }

    [Fact]
    public async Task Reads_and_writes_are_recorded_with_their_source_and_timings()
    {
        await using var app = await StartAsync(Registration.Scoped, web =>
            web.MapGet("/writes", async (AppDbContext db, CancellationToken ct) =>
            {
                await using var transaction = await db.Database.BeginTransactionAsync(ct);
                db.Users.Add(new User { Name = "Rolled back" });
                await db.SaveChangesAsync(ct);
                await db.Users.Where(u => u.Name == "Rolled back").ExecuteDeleteAsync(ct);
                await db.Users.CountAsync(ct);
            }));

        var profile = await GetProfileAsync(app, "/writes");

        Assert.Equal(
            [
                (DbCommandMethod.ExecuteReader, CommandSource.SaveChanges),
                (DbCommandMethod.ExecuteNonQuery, CommandSource.ExecuteDelete),
                (DbCommandMethod.ExecuteReader, CommandSource.LinqQuery),
            ],
            profile.Queries.Select(c => (c.Method, c.Source)));
        Assert.All(profile.Queries, c =>
        {
            Assert.Equal(QueryOutcome.Completed, c.Outcome);
            Assert.True(c.DurationMs > 0);
            Assert.True(c.StartMs + c.DurationMs <= profile.DurationMs);
        });
        Assert.Equal(profile.Queries.OrderBy(c => c.StartMs), profile.Queries);
        Assert.Equal(profile.Queries.Sum(q => q.DurationMs!.Value), profile.Summary.DbTimeMs, tolerance: 0.02);
    }

    [Fact]
    public async Task Time_spent_reading_rows_is_kept_apart_from_the_command_duration()
    {
        await using var app = await StartAsync(Registration.Scoped, web =>
            web.MapGet("/stream", async (AppDbContext db, CancellationToken ct) =>
            {
                await foreach (var _ in db.Users.AsNoTracking().AsAsyncEnumerable().WithCancellation(ct))
                    await Task.Delay(50, ct);
            }));

        var command = Assert.Single((await GetProfileAsync(app, "/stream")).Queries);

        Assert.True(command.ReadMs >= 250, $"Read for {command.ReadMs} ms.");
        Assert.True(command.DurationMs < command.ReadMs);
    }

    [Fact]
    public async Task A_database_error_reaches_the_application_untouched()
    {
        Exception? seen = null;
        await using var app = await StartAsync(Registration.Scoped, web =>
        {
            web.Use(async (HttpContext context, RequestDelegate next) =>
            {
                try
                {
                    await next(context);
                }
                catch (Exception exception)
                {
                    seen = exception;
                    throw;
                }
            });
            web.MapGet("/broken", (AppDbContext db, CancellationToken ct) =>
                db.Database.ExecuteSqlAsync($"DELETE FROM missing_table", ct));
        });

        var profile = await GetProfileAsync(app, "/broken");

        Assert.Equal(PostgresErrorCodes.UndefinedTable, Assert.IsType<PostgresException>(seen).SqlState);
        Assert.Equal(ProfileOutcome.Failed, profile.Outcome);
        var command = Assert.Single(profile.Queries);
        Assert.Equal(QueryOutcome.Failed, command.Outcome);
        Assert.Equal(new RecordError(nameof(PostgresException), PostgresErrorCodes.UndefinedTable), command.Error);
    }

    [Fact]
    public async Task A_cancelled_command_is_not_reported_as_an_error()
    {
        await using var app = await StartAsync(Registration.Scoped, web =>
            web.MapGet("/cancelled", async (AppDbContext db, CancellationToken ct) =>
            {
                await db.Database.OpenConnectionAsync(ct);
                using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(ct);
                cancellation.CancelAfter(100);
                await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
                    db.Database.ExecuteSqlAsync($"SELECT pg_sleep(30)", cancellation.Token));
            }));

        var profile = await GetProfileAsync(app, "/cancelled");

        Assert.Equal(ProfileOutcome.Completed, profile.Outcome);
        var command = Assert.Single(profile.Queries);
        Assert.Equal(QueryOutcome.Cancelled, command.Outcome);
        Assert.Null(command.Error);
    }

    [Fact]
    public async Task Other_apps_and_listeners_in_the_process_do_not_duplicate_commands()
    {
        using var everything = DiagnosticListener.AllListeners.Subscribe(new SubscribeToEverything());
        await using var app = await StartAsync(Registration.Scoped, MapCount);
        await using var other = await StartAsync(Registration.Scoped, MapCount);

        var profile = await GetProfileAsync(app, "/count");

        Assert.Equal(QueryOutcome.Completed, Assert.Single(profile.Queries).Outcome);
        Assert.Empty(other.History.Snapshot());
    }

    [Fact]
    public async Task Queries_outside_a_request_run_without_being_recorded()
    {
        await using var app = await StartAsync(Registration.Scoped, _ => { });
        await using var scope = app.Services.CreateAsyncScope();

        Assert.Equal(6, await scope.ServiceProvider.GetRequiredService<AppDbContext>().Users.CountAsync(Ct));
        Assert.Empty(app.History.Snapshot());
    }

    [Fact]
    public async Task A_query_before_the_request_does_not_hide_the_ones_inside_it()
    {
        await using var app = await StartAsync(Registration.Pooled, MapCount,
            services => services.AddLogging(logging => logging.ClearProviders()));
        await using (var scope = app.Services.CreateAsyncScope())
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().Users.CountAsync(Ct);

        Assert.Single((await GetProfileAsync(app, "/count")).Queries);
    }

    [Fact]
    public async Task A_failure_inside_the_profiler_does_not_break_the_query()
    {
        var clock = new BreakableClock();
        await using var app = await StartAsync(Registration.Scoped, web =>
            web.MapGet("/count", async (AppDbContext db, CancellationToken ct) =>
            {
                clock.Broken = true;
                var count = await db.Users.CountAsync(ct);
                clock.Broken = false;
                return count;
            }),
            services => services.AddSingleton<TimeProvider>(clock));

        Assert.Equal("6", await app.Client.GetStringAsync("/count", Ct));
        Assert.Empty(Assert.Single(app.History.Snapshot()).Queries);
    }

    [Fact]
    public async Task Capture_stops_when_the_observer_is_disposed()
    {
        var recorder = Recorders.Create();
        await using var services = new ServiceCollection()
            .AddLogging()
            .AddSingleton<IConfiguration>(new ConfigurationBuilder().Build())
            .AddSingleton<IHostEnvironment>(new HostingEnvironment { ContentRootPath = AppContext.BaseDirectory })
            .AddQueryProfiler(options => options.CaptureOrigin = false)
            .BuildServiceProvider();
        using var _ = services.GetRequiredService<ProfileContext>().Enter(recorder);
        var observer = services.GetRequiredService<EfCoreCommandObserver>();
        await using var db = new AppDbContext(
            new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(postgres.ConnectionString).Options);

        observer.Start();
        await db.Users.CountAsync(Ct);
        observer.Dispose();
        await db.Posts.CountAsync(Ct);

        var profile = recorder.Complete(new DefaultHttpContext(), ProfileOutcome.Completed);
        Assert.Contains("\"Users\"", Assert.Single(profile.Queries).Sql);
    }

    private static void MapCount(WebApplication web) =>
        web.MapGet("/count", (AppDbContext db, CancellationToken ct) => db.Users.CountAsync(ct));

    internal static async Task<Profile> GetProfileAsync(ProfiledApp app, string url)
    {
        var response = await app.Client.GetAsync(url, Ct);
        var token = Assert.Single(response.Headers.GetValues(QueryProfilerMiddleware.TokenHeader));
        return await app.WaitForProfileAsync(token);
    }

    internal Task<ProfiledApp> StartAppAsync(
        Action<WebApplication> map, Action<IServiceCollection>? configure = null, bool sensitiveDataLogging = false) =>
        StartAsync(Registration.Scoped, map, configure, sensitiveDataLogging);

    private Task<ProfiledApp> StartAsync(
        Registration registration,
        Action<WebApplication> map,
        Action<IServiceCollection>? configure = null,
        bool sensitiveDataLogging = false) =>
        ProfiledApp.StartAsync(map, services: services =>
        {
            Action<DbContextOptionsBuilder> options = db =>
                db.UseNpgsql(postgres.ConnectionString).EnableSensitiveDataLogging(sensitiveDataLogging);
            _ = registration switch
            {
                Registration.Scoped => services.AddDbContext<AppDbContext>(options),
                Registration.Pooled => services.AddDbContextPool<AppDbContext>(options),
                Registration.Factory => services.AddDbContextFactory<AppDbContext>(options),
                _ => services.AddPooledDbContextFactory<AppDbContext>(options),
            };
            if (registration is Registration.Factory or Registration.PooledFactory)
                services.AddScoped(provider => provider.GetRequiredService<IDbContextFactory<AppDbContext>>().CreateDbContext());
            configure?.Invoke(services);
        });

    private sealed class BreakableClock : TimeProvider
    {
        public volatile bool Broken;

        public override long GetTimestamp() =>
            Broken ? throw new InvalidOperationException("Broken clock") : base.GetTimestamp();
    }

    private sealed class SubscribeToEverything : IObserver<DiagnosticListener>, IObserver<KeyValuePair<string, object?>>
    {
        public void OnNext(DiagnosticListener listener) => listener.Subscribe(this);

        public void OnNext(KeyValuePair<string, object?> diagnostic)
        {
        }

        public void OnCompleted()
        {
        }

        public void OnError(Exception error)
        {
        }
    }
}
