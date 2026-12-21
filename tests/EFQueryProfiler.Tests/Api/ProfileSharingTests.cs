using System.Diagnostics;
using System.Net;
using System.Text;
using System.Text.Json;
using System.Net.Http.Json;
using EFQueryProfiler.Analysis;
using EFQueryProfiler.Api;
using EFQueryProfiler.Storage;
using EFQueryProfiler.Tests.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Time.Testing;
using Samples.Shared.Data;

namespace EFQueryProfiler.Tests.Api;

public sealed class ProfileSharingTests(PostgresFixture postgres)
{
    private const string Key = "a-key-for-the-tests";
    private const string Panel = "http://localhost/_profiler";

    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Without_a_key_the_panel_takes_no_profiles()
    {
        await using var panel = await ProfiledApp.StartAsync(_ => { });

        using var response = await panel.Client.SendAsync(Upload(Json(1, Sent(queries: 1))), Ct);

        Assert.Equal(HttpStatusCode.MethodNotAllowed, response.StatusCode);
    }

    [Fact]
    public async Task The_panel_takes_a_profile_only_with_its_key_from_another_process_in_its_schema()
    {
        await using var panel = await StartPanelAsync(services =>
            services.Replace(ServiceDescriptor.Singleton(new ProfileLimits { UploadBytes = 16 * 1024 })));
        var profile = Sent(queries: 1);

        Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync(panel, Upload(Json(1, profile), key: null)));
        Assert.Equal(HttpStatusCode.Unauthorized, await StatusAsync(panel, Upload(Json(1, profile), key: Key + "!")));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(panel, Upload(Json(1, profile), origin: "http://localhost:5173")));
        Assert.Equal(HttpStatusCode.Forbidden, await StatusAsync(panel, Upload(Json(1, profile), action: false)));
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, await StatusAsync(panel, Upload(Json(1, profile), media: "text/plain")));
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, await StatusAsync(panel, Upload(Json(1, Sent(queries: 300)))));
        Assert.Equal(HttpStatusCode.BadRequest, await StatusAsync(panel, Upload(Json(1, profile, schema: 2))));
        Assert.Equal(HttpStatusCode.BadRequest, await StatusAsync(panel, Upload(Json(1, profile with { Token = "ABCDEF" }))));
        Assert.Equal(HttpStatusCode.BadRequest, await StatusAsync(panel, Upload(Json(0, profile))));
        Assert.Equal(HttpStatusCode.BadRequest, await StatusAsync(panel, Upload("{\"schemaVersion\": 1")));
        Assert.Empty(panel.History.Snapshot());

        var asked = profile with { Queries = [profile.Queries[0] with { Database = new DatabaseReference("AppDbContext", "postgres", Measurable: true) }] };
        Assert.Equal(HttpStatusCode.NoContent, await StatusAsync(panel, Upload(Json(1, asked))));
        var kept = Assert.Single(panel.History.Snapshot());
        Assert.Equal((profile.Token, ProfileKind.Task, "import-users", true), (kept.Token, kept.Kind, kept.Request.Url, kept.Received));
        Assert.Equal(profile.Queries[0].Sql, kept.Queries[0].Sql);
        // Its connection is the other process's: this panel cannot ask about it.
        Assert.Null(kept.Queries[0].Database);
        var tasks = await panel.Client.GetFromJsonAsync<JsonElement>("/_profiler/api/profiles?kind=task", Ct);
        Assert.True(Assert.Single(tasks.EnumerateArray()).GetProperty("received").GetBoolean());
    }

    [Fact]
    public async Task A_later_revision_replaces_a_profile_and_an_earlier_or_repeated_one_does_not()
    {
        await using var panel = await StartPanelAsync();
        var running = Sent(queries: 1) with { Outcome = ProfileOutcome.Running };
        var ended = Sent(queries: 3) with { Token = running.Token };

        var kept = new List<ProfileOutcome>();
        foreach (var (revision, profile) in (List<(int, Profile)>)[(2, running), (1, ended), (2, ended), (3, ended)])
        {
            Assert.Equal(HttpStatusCode.NoContent, await StatusAsync(panel, Upload(Json(revision, profile))));
            kept.Add(Assert.Single(panel.History.Snapshot()).Outcome);
        }

        Assert.Equal([ProfileOutcome.Running, ProfileOutcome.Running, ProfileOutcome.Running, ProfileOutcome.Completed], kept);
    }

    [Fact]
    public void The_session_analysis_leaves_out_what_no_database_here_can_answer()
    {
        var profile = Sent(queries: 1);
        var asked = profile with { Queries = [profile.Queries[0] with { Database = new DatabaseReference("AppDbContext", "postgres", Measurable: true) }] };

        Assert.Single(SessionAnalyzer.Shapes([asked]));
        // As a received profile's, once the panel took away its database.
        Assert.Empty(SessionAnalyzer.Shapes([profile]));
    }

    [Fact]
    public void A_profile_sent_never_replaces_one_of_this_process()
    {
        var history = new ProfileHistory(new ProfileLimits(), new ProfileEvents(new ProfileLimits()));
        var own = Sent(queries: 1);
        history.Add(own);

        Assert.False(history.Receive(Sent(queries: 2) with { Token = own.Token }, revision: 5));
        Assert.Single(Assert.Single(history.Snapshot()).Queries);
    }

    [Fact]
    public async Task A_console_apps_run_reaches_the_panel_and_the_terminal_says_where()
    {
        await using var panel = await StartPanelAsync();
        var output = new StringWriter();
        var host = BuildSender(panel.Server.CreateHandler(), output);

        await CountUsersAsync(host.Services, times: 2);
        host.Dispose();

        var script = Assert.Single(panel.History.Snapshot());
        Assert.Equal((ProfileKind.Script, 2), (script.Kind, script.Queries.Length));
        Assert.Contains($"  {Panel}/{script.Token}", output.ToString());
    }

    [Fact]
    public async Task A_task_that_runs_long_shows_in_the_panel_as_it_grows()
    {
        await using var panel = await StartPanelAsync();
        var time = new FakeTimeProvider();
        using var host = BuildSender(panel.Server.CreateHandler(), time: time);
        var counted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var go = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var task = host.Services.ProfileTaskAsync("import-users", async (scope, ct) =>
        {
            var db = scope.GetRequiredService<AppDbContext>();
            await db.Users.CountAsync(ct);
            counted.SetResult();
            await go.Task.WaitAsync(ct);
            await db.Users.CountAsync(ct);
        }, Ct);
        await counted.Task.WaitAsync(Ct);
        time.Advance(new ProfileLimits().SnapshotEvery);
        var running = await WaitForAsync(panel, p => p.Outcome == ProfileOutcome.Running);
        go.SetResult();
        await task;
        var ended = await WaitForAsync(panel, p => p.Outcome == ProfileOutcome.Completed);

        Assert.Equal((1, 2), (running.Queries.Length, ended.Queries.Length));
        Assert.Equal(running.Token, Assert.Single(panel.History.Snapshot()).Token);
    }

    [Fact]
    public async Task Sending_again_after_a_lost_answer_keeps_one_profile()
    {
        await using var panel = await StartPanelAsync();
        var lossy = new LosesFirstAnswer(panel.Server.CreateHandler());
        var host = BuildSender(lossy);

        await CountUsersAsync(host.Services, times: 1);
        host.Dispose();

        Assert.Equal(2, lossy.Calls);
        Assert.Single(panel.History.Snapshot());
    }

    [Fact]
    public async Task A_panel_that_is_not_there_never_holds_up_the_work()
    {
        var logs = new LogCollector();
        var worker = BuildSender(new NobodyThere(), logs: logs);
        var history = worker.Services.GetRequiredService<ProfileHistory>();
        var output = new StringWriter();
        var script = BuildSender(new NobodyThere(), output);

        var started = Stopwatch.GetTimestamp();
        for (var i = 0; i < 3; i++)
            await worker.Services.ProfileTaskAsync("import-users", (scope, ct) => scope.GetRequiredService<AppDbContext>().Users.CountAsync(ct), Ct);
        var working = Stopwatch.GetElapsedTime(started);
        worker.Dispose();
        await CountUsersAsync(script.Services, times: 1);
        script.Dispose();

        Assert.True(working < TimeSpan.FromSeconds(1), $"The tasks took {working}.");
        Assert.Equal(3, history.Snapshot().Count);
        // Said once, not for every profile.
        Assert.Single(logs.From("EFQueryProfiler.Capture.ProfileSender"));
        Assert.Contains($"  not sent: no panel answered at {Panel}", output.ToString());
    }

    private static Task<ProfiledApp> StartPanelAsync(Action<IServiceCollection>? services = null) =>
        ProfiledApp.StartAsync(_ => { }, settings: new() { ["EF_QUERY_PROFILER_RECEIVER_KEY"] = Key }, services: services);

    private IHost BuildSender(HttpMessageHandler handler, StringWriter? output = null, FakeTimeProvider? time = null, LogCollector? logs = null)
    {
        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = "Development", DisableDefaults = true });
        builder.Services.AddSampleDatabase(postgres.ConnectionString).AddQueryProfiler(options =>
        {
            options.SendTo = Panel;
            options.ReceiverKey = Key;
            options.SendHandler = handler;
            options.Output = output ?? TextWriter.Null;
        });
        if (time is not null)
            builder.Services.Replace(ServiceDescriptor.Singleton<TimeProvider>(time));
        if (logs is not null)
            builder.Logging.AddProvider(logs);
        var host = builder.Build();
        host.UseQueryProfiler();
        return host;
    }

    private static async Task<Profile> WaitForAsync(ProfiledApp panel, Func<Profile, bool> match)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (true)
        {
            if (panel.History.Snapshot().FirstOrDefault(match) is { } profile)
                return profile;
            await Task.Delay(10, timeout.Token);
        }
    }

    private static async Task CountUsersAsync(IServiceProvider services, int times)
    {
        await using var scope = services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        for (var i = 0; i < times; i++)
            await db.Users.CountAsync(Ct);
    }

    private static Profile Sent(int queries)
    {
        var recorder = Recorders.Create();
        recorder.Kind = ProfileKind.Task;
        recorder.Url = "import-users";
        for (var i = 0; i < queries; i++)
            recorder.Begin(Guid.NewGuid(), $"SELECT {i} FROM \"Users\" WHERE \"Name\" = 'padding the profile so that it weighs something'");
        return recorder.Complete(ProfileOutcome.Completed);
    }

    private static string Json(int revision, Profile profile, int schema = ProfileUpload.CurrentSchema) =>
        JsonSerializer.Serialize(new ProfileUpload(schema, revision, profile), ProfileJson.Default.ProfileUpload);

    private static HttpRequestMessage Upload(string json, string? key = Key, string? origin = null, bool action = true, string media = "application/json")
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/_profiler/api/profiles") { Content = new StringContent(json, Encoding.UTF8, media) };
        if (key is not null)
            request.Headers.Add(ProfileReceiver.KeyHeader, key);
        if (origin is not null)
            request.Headers.Add("Origin", origin);
        if (action)
            request.Headers.Add("X-Query-Profiler", "1");
        return request;
    }

    private static async Task<HttpStatusCode> StatusAsync(ProfiledApp panel, HttpRequestMessage request)
    {
        using (request)
        using (var response = await panel.Client.SendAsync(request, Ct))
            return response.StatusCode;
    }

    /// <summary>The panel keeps the first profile, but its answer never comes back.</summary>
    private sealed class LosesFirstAnswer(HttpMessageHandler inner) : DelegatingHandler(inner)
    {
        public int Calls;

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var response = await base.SendAsync(request, cancellationToken);
            if (Interlocked.Increment(ref Calls) > 1)
                return response;
            response.Dispose();
            throw new HttpRequestException("The connection was reset.");
        }
    }

    private sealed class NobodyThere : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromException<HttpResponseMessage>(new HttpRequestException("Connection refused."));
    }
}
