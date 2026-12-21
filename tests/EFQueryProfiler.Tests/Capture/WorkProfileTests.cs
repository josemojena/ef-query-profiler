using System.Net.WebSockets;
using EFQueryProfiler.Storage;
using EFQueryProfiler.Tests.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Time.Testing;
using Samples.Shared.Data;

namespace EFQueryProfiler.Tests.Capture;

public sealed class WorkProfileTests(PostgresFixture postgres)
{
    private static readonly TimeSpan Quiet = new ProfileLimits().BackgroundIdle;

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task What_the_app_does_before_it_listens_is_its_startup()
    {
        await using var app = Build();

        await CountUsersAsync(app.Services, times: 2);
        await app.StartAsync(Ct);

        var startup = Assert.Single(History(app).Snapshot());
        Assert.Equal((ProfileKind.Startup, app.Environment.ApplicationName, 2), (startup.Kind, startup.Request.Url, startup.Queries.Length));
        Assert.Null(startup.Response);
    }

    [Fact]
    public async Task Queries_between_requests_go_to_bursts_that_end_after_a_quiet_while()
    {
        var time = new FakeTimeProvider();
        await using var app = Build(time);
        await app.StartAsync(Ct);

        await CountUsersAsync(app.Services, times: 2);
        time.Advance(Quiet - TimeSpan.FromMilliseconds(1));
        Assert.Empty(History(app).Snapshot());
        time.Advance(TimeSpan.FromMilliseconds(1));
        await CountUsersAsync(app.Services, times: 1);
        time.Advance(Quiet);

        var bursts = History(app).Snapshot();
        Assert.Equal([1, 2], bursts.Select(p => p.Queries.Length));
        Assert.All(bursts, burst =>
        {
            Assert.Equal(ProfileKind.Background, burst.Kind);
            // Named by the app's line that ran its first query.
            Assert.StartsWith("tests/EFQueryProfiler.Tests/Capture/WorkProfileTests.cs:", burst.Request.Url);
        });
    }

    [Fact]
    public async Task A_burst_waits_for_the_rows_the_app_still_reads()
    {
        var time = new FakeTimeProvider();
        await using var app = Build(time);
        await app.StartAsync(Ct);

        await using (var scope = app.Services.CreateAsyncScope())
        {
            await foreach (var _ in scope.ServiceProvider.GetRequiredService<AppDbContext>().Users.AsNoTracking().AsAsyncEnumerable().WithCancellation(Ct))
            {
                time.Advance(Quiet);
                Assert.Empty(History(app).Snapshot());
            }
        }
        time.Advance(Quiet);

        Assert.True(Assert.Single(Assert.Single(History(app).Snapshot()).Queries).Rows > 0);
    }

    [Fact]
    public async Task A_connection_opened_and_closed_with_no_query_is_no_profile()
    {
        var time = new FakeTimeProvider();
        await using var app = Build(time);
        await app.StartAsync(Ct);

        await using (var scope = app.Services.CreateAsyncScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
            await db.Database.OpenConnectionAsync(Ct);
            await db.Database.CloseConnectionAsync();
        }
        time.Advance(Quiet);

        Assert.Empty(History(app).Snapshot());
    }

    [Fact]
    public async Task A_request_the_profiler_has_no_room_for_is_not_taken_for_work_between_requests()
    {
        var time = new FakeTimeProvider();
        await using var app = Build(time, services: services => services.Replace(ServiceDescriptor.Singleton(new ProfileLimits { ActiveProfiles = 0 })));
        app.MapGet("/users", (AppDbContext db, CancellationToken ct) => db.Users.CountAsync(ct));
        await app.StartAsync(Ct);

        await app.GetTestClient().GetStringAsync("/users", Ct);
        time.Advance(Quiet);

        Assert.Empty(History(app).Snapshot());
    }

    [Fact]
    public async Task A_middleware_before_the_profiler_queries_inside_its_request_not_between_requests()
    {
        var time = new FakeTimeProvider();
        await using var app = Build(time, first: web => web.Use(async (context, next) =>
        {
            await context.RequestServices.GetRequiredService<AppDbContext>().Users.CountAsync(context.RequestAborted);
            await next(context);
        }));
        app.MapGet("/users", (AppDbContext db, CancellationToken ct) => db.Users.CountAsync(ct));
        await app.StartAsync(Ct);

        await app.GetTestClient().GetStringAsync("/users", Ct);
        time.Advance(Quiet);

        var request = Assert.Single(History(app).Snapshot());
        Assert.Equal((ProfileKind.Api, 1), (request.Kind, request.Queries.Length));
    }

    [Fact]
    public async Task A_websocket_is_no_request_and_its_queries_go_to_bursts()
    {
        var time = new FakeTimeProvider();
        await using var app = Build(time);
        app.UseWebSockets();
        app.Map("/circuit", async (HttpContext context, AppDbContext db) =>
        {
            using var socket = await context.WebSockets.AcceptWebSocketAsync();
            var buffer = new byte[16];
            while ((await socket.ReceiveAsync(buffer, context.RequestAborted)).MessageType != WebSocketMessageType.Close)
            {
                await db.Users.CountAsync(context.RequestAborted);
                await socket.SendAsync("counted"u8.ToArray(), WebSocketMessageType.Text, endOfMessage: true, context.RequestAborted);
            }
            await socket.CloseAsync(WebSocketCloseStatus.NormalClosure, null, context.RequestAborted);
        });
        await app.StartAsync(Ct);
        using var client = await app.GetTestServer().CreateWebSocketClient().ConnectAsync(new Uri("ws://localhost/circuit"), Ct);

        for (var click = 0; click < 2; click++)
        {
            await client.SendAsync("click"u8.ToArray(), WebSocketMessageType.Text, endOfMessage: true, Ct);
            await client.ReceiveAsync(new byte[16], Ct);
            time.Advance(Quiet);
        }

        // One burst per click, while the socket stays open.
        var bursts = History(app).Snapshot();
        Assert.Equal([(ProfileKind.Background, 1), (ProfileKind.Background, 1)], bursts.Select(p => (p.Kind, p.Queries.Length)));
        await client.CloseAsync(WebSocketCloseStatus.NormalClosure, null, Ct);
    }

    [Fact]
    public async Task An_app_takes_only_the_contexts_its_own_services_made()
    {
        var time = new FakeTimeProvider();
        await using var app = Build(time);
        await using var other = Build(time);
        await app.StartAsync(Ct);
        await other.StartAsync(Ct);

        await CountUsersAsync(other.Services, times: 1);
        await using (var made = new AppDbContext(new DbContextOptionsBuilder<AppDbContext>().UseNpgsql(postgres.ConnectionString).Options))
            await made.Users.CountAsync(Ct);
        time.Advance(Quiet);

        Assert.Empty(History(app).Snapshot());
        Assert.Equal(ProfileKind.Background, Assert.Single(History(other).Snapshot()).Kind);
    }

    [Fact]
    public async Task Two_workers_and_a_request_at_once_keep_three_profiles_of_their_own()
    {
        var time = new FakeTimeProvider();
        var arrived = 0;
        var all = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        async Task MeetAsync()
        {
            if (Interlocked.Increment(ref arrived) == 3)
                all.SetResult();
            await all.Task.WaitAsync(TimeSpan.FromSeconds(5), Ct);
        }

        // AddHostedService() would keep only the first: it adds one service per implementation type.
        await using var app = Build(time, services: services => services
            .AddSingleton<IHostedService>(provider => new CountingWorker(provider, "import-users", 1, MeetAsync))
            .AddSingleton<IHostedService>(provider => new CountingWorker(provider, "send-digest", 2, MeetAsync)));
        app.MapGet("/users", async (AppDbContext db, CancellationToken ct) =>
        {
            await MeetAsync();
            for (var i = 0; i < 3; i++)
                await db.Users.CountAsync(ct);
        });
        await app.StartAsync(Ct);

        await app.GetTestClient().GetStringAsync("/users", Ct);
        await WaitForAsync(() => History(app).Snapshot().Count(p => p.Kind == ProfileKind.Task) == 2);
        time.Advance(Quiet);

        var kept = History(app).Snapshot().OrderBy(p => p.Queries.Length).ToList();
        Assert.Equal(
            [(ProfileKind.Task, "import-users", 1), (ProfileKind.Task, "send-digest", 2), (ProfileKind.Api, "/users", 3)],
            kept.Select(p => (p.Kind, p.Request.Url, p.Queries.Length)));
    }

    [Fact]
    public async Task A_task_inside_a_request_hands_the_request_back_its_queries()
    {
        await using var app = Build();
        app.MapGet("/import", async (AppDbContext db, IServiceProvider services, CancellationToken ct) =>
        {
            await db.Users.CountAsync(ct);
            var users = await services.ProfileTaskAsync("import-users", (scope, ct) =>
                scope.GetRequiredService<AppDbContext>().Users.CountAsync(ct), ct);
            await db.Posts.CountAsync(ct);
            return users;
        });
        await app.StartAsync(Ct);

        await app.GetTestClient().GetStringAsync("/import", Ct);

        var kept = History(app).Snapshot();
        Assert.Equal(
            [(ProfileKind.Api, 2), (ProfileKind.Task, 1)],
            kept.OrderBy(p => p.Kind).Select(p => (p.Kind, p.Queries.Length)));
        Assert.Contains("\"Posts\"", kept.Single(p => p.Kind == ProfileKind.Api).Queries[1].Sql);
    }

    [Fact]
    public async Task A_task_that_fails_or_is_cancelled_says_so_and_the_terminal_names_it()
    {
        var output = new StringWriter();
        await using var app = Build(options: options =>
        {
            options.Log = true;
            options.Output = output;
        });
        await app.StartAsync(Ct);
        using var cancel = new CancellationTokenSource();

        await Assert.ThrowsAsync<InvalidOperationException>(() => app.Services.ProfileTaskAsync("import-users", async (scope, ct) =>
        {
            await scope.GetRequiredService<AppDbContext>().Users.CountAsync(ct);
            throw new InvalidOperationException("The file is empty.");
        }, Ct));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => app.Services.ProfileTaskAsync("send-digest", async (_, ct) =>
        {
            await cancel.CancelAsync();
            ct.ThrowIfCancellationRequested();
        }, cancel.Token));

        Assert.Equal(
            [("send-digest", ProfileOutcome.Cancelled), ("import-users", ProfileOutcome.Failed)],
            History(app).Snapshot().Select(p => (p.Request.Url, p.Outcome)));
        Assert.Matches(@"^\[ef-query-profiler\] task import-users failed · 1 query · ", output.ToString());
    }

    [Fact]
    public async Task Without_the_profiler_a_task_only_runs_in_a_scope_of_its_own()
    {
        await using var app = Build(environment: "Production");
        await app.StartAsync(Ct);
        await using var bare = new ServiceCollection().AddSampleDatabase(postgres.ConnectionString).BuildServiceProvider();

        var counted = await app.Services.ProfileTaskAsync("count", (scope, ct) => scope.GetRequiredService<AppDbContext>().Users.CountAsync(ct), Ct);
        var again = await bare.ProfileTaskAsync("count", (scope, ct) => scope.GetRequiredService<AppDbContext>().Users.CountAsync(ct), Ct);

        Assert.Equal(counted, again);
        Assert.Empty(History(app).Snapshot());
    }

    [Fact]
    public async Task A_console_app_that_never_runs_is_one_script_printed_as_it_ends()
    {
        var output = new StringWriter();
        var host = BuildHost(output);
        host.UseQueryProfiler();
        var history = host.Services.GetRequiredService<ProfileHistory>();

        await CountUsersAsync(host.Services, times: 2);
        host.Dispose();

        var script = Assert.Single(history.Snapshot());
        Assert.Equal((ProfileKind.Script, 2), (script.Kind, script.Queries.Length));
        Assert.Matches($@"^\[ef-query-profiler\] script {script.Request.Url} · 2 queries · [\d.]+ ms in db · ", output.ToString());
    }

    [Fact]
    public async Task A_console_app_serves_from_its_first_task_on()
    {
        var output = new StringWriter();
        var host = BuildHost(output);
        host.UseQueryProfiler();
        var history = host.Services.GetRequiredService<ProfileHistory>();

        await CountUsersAsync(host.Services, times: 1);
        await host.Services.ProfileTaskAsync("import-users", (scope, ct) => scope.GetRequiredService<AppDbContext>().Users.CountAsync(ct), Ct);
        host.Dispose();

        Assert.Equal([ProfileKind.Task, ProfileKind.Startup], history.Snapshot().Select(p => p.Kind));
        Assert.Empty(output.ToString());
    }

    private WebApplication Build(
        FakeTimeProvider? time = null,
        string environment = "Development",
        Action<WebApplication>? first = null,
        Action<QueryProfilerOptions>? options = null,
        Action<IServiceCollection>? services = null)
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { EnvironmentName = environment });
        builder.WebHost.UseTestServer();
        builder.Services.AddSampleDatabase(postgres.ConnectionString).AddQueryProfiler(options);
        if (time is not null)
            builder.Services.Replace(ServiceDescriptor.Singleton<TimeProvider>(time));
        services?.Invoke(builder.Services);
        var app = builder.Build();
        first?.Invoke(app);
        app.UseQueryProfiler();
        return app;
    }

    private IHost BuildHost(StringWriter output)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = "Development", DisableDefaults = true });
        builder.Services.AddSampleDatabase(postgres.ConnectionString).AddQueryProfiler(options => options.Output = output);
        return builder.Build();
    }

    private static ProfileHistory History(WebApplication app) => app.Services.GetRequiredService<ProfileHistory>();

    private static async Task WaitForAsync(Func<bool> done)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (!done())
            await Task.Delay(10, timeout.Token);
    }

    /// <summary>A hosted service that runs one task, as a queue worker runs a job.</summary>
    private sealed class CountingWorker(IServiceProvider services, string name, int queries, Func<Task> meet) : BackgroundService
    {
        protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
            services.ProfileTaskAsync(name, async (scope, ct) =>
            {
                await meet();
                var db = scope.GetRequiredService<AppDbContext>();
                for (var i = 0; i < queries; i++)
                    await db.Users.CountAsync(ct);
            }, stoppingToken);
    }

    private static async Task CountUsersAsync(IServiceProvider services, int times)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        for (var i = 0; i < times; i++)
            await db.Users.CountAsync(Ct);
    }
}
