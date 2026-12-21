using System.Net;
using EFQueryProfiler.Capture;
using EFQueryProfiler.Storage;
using EFQueryProfiler.Tests.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace EFQueryProfiler.Tests.Capture;

public sealed class MiddlewareTests
{
    private const string TokenHeader = QueryProfilerMiddleware.TokenHeader;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Concurrent_requests_each_get_their_own_profile()
    {
        await using var app = await ProfiledApp.StartAsync(web => web.MapGet("/items/{id:int}", async (int id, ProfileContext profiles) =>
        {
            await Task.Delay(Random.Shared.Next(5, 30));
            return profiles.Current?.Token;
        }));

        var responses = await Task.WhenAll(Enumerable.Range(1, 20).Select(id => app.Client.GetAsync($"/items/{id}", Ct)));

        var tokens = new List<string>();
        foreach (var response in responses)
        {
            var token = Assert.Single(response.Headers.GetValues(TokenHeader));
            Assert.Equal(token, await response.Content.ReadAsStringAsync(Ct));
            tokens.Add(token);
        }
        Assert.Equal(20, tokens.Distinct().Count());

        var profiles = app.History.Snapshot();
        Assert.Equal(tokens.Order(), profiles.Select(p => p.Token).Order());
        Assert.All(profiles, p =>
        {
            Assert.Equal("GET", p.Request.Method);
            Assert.Equal("/items/{id:int}", p.Request.Route);
            Assert.Equal(200, p.Response?.Status);
            Assert.Equal(ProfileOutcome.Completed, p.Outcome);
        });
    }

    [Theory]
    [InlineData("/site.css")]
    [InlineData("/app.js")]
    [InlineData("/logo.png")]
    [InlineData("/font.woff2")]
    [InlineData("/unchanged")]
    public async Task Files_a_page_loads_that_ran_no_query_are_not_kept(string path)
    {
        await using var app = await ProfiledApp.StartAsync(MapFiles);

        var response = await app.Client.GetAsync(path, Ct);
        await app.Client.GetAsync("/data", Ct);

        Assert.True(response.IsSuccessStatusCode || response.StatusCode == HttpStatusCode.NotModified);
        Assert.Equal(["/data"], app.History.Snapshot().Select(p => p.Request.Url));
    }

    [Fact]
    public async Task A_script_that_ran_a_query_is_kept()
    {
        await using var app = await ProfiledApp.StartAsync(web => web.MapGet("/config.js", (ProfileContext profiles) =>
        {
            profiles.Current!.Begin(Guid.NewGuid(), "SELECT 1");
            return Results.Text("window.config = {};", "text/javascript");
        }));

        await app.Client.GetAsync("/config.js", Ct);

        Assert.Equal(1, Assert.Single(app.History.Snapshot()).Summary.QueryCount);
    }

    private static void MapFiles(WebApplication web)
    {
        web.MapGet("/site.css", () => Results.Text("body {}", "text/css"));
        web.MapGet("/app.js", () => Results.Text("export {};", "text/javascript; charset=utf-8"));
        web.MapGet("/logo.png", () => Results.Bytes([137, 80, 78, 71], "image/png"));
        web.MapGet("/font.woff2", () => Results.Bytes([119, 79, 70, 50], "font/woff2"));
        web.MapGet("/unchanged", () => Results.StatusCode(StatusCodes.Status304NotModified));
        web.MapGet("/data", () => Results.Json(new { ok = true }));
    }

    [Fact]
    public async Task A_page_and_an_api_call_are_told_apart_and_the_query_string_is_not_kept()
    {
        await using var app = await ProfiledApp.StartAsync(web => web.MapGet("/search", () => "ok"));
        using var page = new HttpRequestMessage(HttpMethod.Get, "/search?token=s3cret") { Headers = { { "Accept", "text/html" } } };

        var pageResponse = await app.Client.SendAsync(page, Ct);
        var apiResponse = await app.Client.GetAsync("/search?token=s3cret", Ct);

        var pageProfile = await app.WaitForProfileAsync(Assert.Single(pageResponse.Headers.GetValues(TokenHeader)));
        var apiProfile = await app.WaitForProfileAsync(Assert.Single(apiResponse.Headers.GetValues(TokenHeader)));
        Assert.Equal(ProfileKind.Document, pageProfile.Kind);
        Assert.Equal(ProfileKind.Api, apiProfile.Kind);
        Assert.All([pageProfile, apiProfile], p => Assert.Equal("/search", p.Request.Url));
    }

    [Fact]
    public async Task Requests_past_the_active_limit_run_unprofiled()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var app = await ProfiledApp.StartAsync(
            web =>
            {
                web.MapGet("/wait", async () =>
                {
                    entered.TrySetResult();
                    await release.Task;
                });
                web.MapGet("/ok", () => "ok");
            },
            services: services => services.AddSingleton(new ProfileLimits { ActiveProfiles = 1 }));

        var waiting = app.Client.GetAsync("/wait", Ct);
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), Ct);
        var during = await app.Client.GetAsync("/ok", Ct);
        release.SetResult();
        await waiting;
        var after = await app.Client.GetAsync("/ok", Ct);

        Assert.Equal("ok", await during.Content.ReadAsStringAsync(Ct));
        Assert.False(during.Headers.Contains(TokenHeader));
        Assert.True(after.Headers.Contains(TokenHeader));
    }

    [Fact]
    public async Task Requests_under_the_profiler_path_are_not_profiled()
    {
        await using var app = await ProfiledApp.StartAsync(web => web.MapGet("/_profiler/ping", () => "pong"));

        var response = await app.Client.GetAsync("/_profiler/ping", Ct);

        Assert.False(response.Headers.Contains(TokenHeader));
        Assert.Empty(app.History.Snapshot());
    }

    [Fact]
    public async Task A_failing_endpoint_is_recorded_as_failed_with_an_unknown_status()
    {
        await using var app = await ProfiledApp.StartAsync(web =>
            web.MapGet("/boom", string () => throw new InvalidOperationException("boom")));

        var response = await app.Client.GetAsync("/boom", Ct);

        Assert.Equal(HttpStatusCode.InternalServerError, response.StatusCode);
        var profile = Assert.Single(app.History.Snapshot());
        Assert.Equal(ProfileOutcome.Failed, profile.Outcome);
        Assert.Null(profile.Response);
    }

    [Fact]
    public async Task A_request_the_client_abandons_is_recorded_as_cancelled()
    {
        var entered = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var app = await ProfiledApp.StartAsync(web => web.MapGet("/slow", async (ProfileContext profiles, CancellationToken ct) =>
        {
            entered.TrySetResult(profiles.Current!.Token);
            await Task.Delay(TimeSpan.FromSeconds(30), ct);
        }));
        using var client = CancellationTokenSource.CreateLinkedTokenSource(Ct);

        var request = app.Client.GetAsync("/slow", client.Token);
        var token = await entered.Task.WaitAsync(TimeSpan.FromSeconds(5), Ct);
        await client.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => request);

        var profile = await app.WaitForProfileAsync(token);
        Assert.Equal(ProfileOutcome.Cancelled, profile.Outcome);
    }

    [Theory]
    [InlineData("Production", null)]
    [InlineData("Development", "1")]
    public async Task Nothing_is_profiled_outside_development_or_when_disabled(string environment, string? disabled)
    {
        await using var app = await ProfiledApp.StartAsync(
            web => web.MapGet("/ok", () => "ok"),
            environment,
            new() { ["EF_QUERY_PROFILER_DISABLED"] = disabled });

        var response = await app.Client.GetAsync("/ok", Ct);
        var api = await app.Client.GetAsync("/_profiler/api/profiles", Ct);
        var panel = await app.Client.GetAsync("/_profiler", Ct);
        var script = await app.Client.GetAsync("/_profiler/ui.js", Ct);

        Assert.False(response.Headers.Contains(TokenHeader));
        Assert.Empty(app.History.Snapshot());
        Assert.Equal(HttpStatusCode.NotFound, api.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, panel.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, script.StatusCode);
    }

    [Fact]
    public async Task Invalid_options_stop_the_app_at_startup()
    {
        var error = await Assert.ThrowsAsync<Microsoft.Extensions.Options.OptionsValidationException>(() =>
            ProfiledApp.StartAsync(_ => { }, services: services =>
                services.Configure<QueryProfilerOptions>(options => options.NPlusOneThreshold = 1)));

        Assert.Contains(nameof(QueryProfilerOptions.NPlusOneThreshold), error.Message);
    }

    [Theory]
    [InlineData("_profiler")]
    [InlineData("/_profiler/")]
    [InlineData("/")]
    [InlineData("/debug sql")]
    public async Task A_base_path_that_cannot_prefix_the_routes_stops_the_app_at_startup(string basePath)
    {
        var error = await Assert.ThrowsAsync<Microsoft.Extensions.Options.OptionsValidationException>(() =>
            ProfiledApp.StartAsync(_ => { }, services: services =>
                services.Configure<QueryProfilerOptions>(options => options.BasePath = basePath)));

        Assert.Contains("BasePath must start with /", error.Message);
    }

    [Fact]
    public void Using_the_profiler_without_adding_its_services_fails_with_a_clear_message()
    {
        var app = WebApplication.CreateSlimBuilder().Build();

        var error = Assert.Throws<InvalidOperationException>(() => app.UseQueryProfiler());

        Assert.Contains("AddQueryProfiler", error.Message);
    }
}
