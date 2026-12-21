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
            Assert.Equal("GET", p.Method);
            Assert.Equal("/items/{id:int}", p.Route);
            Assert.Equal(200, p.Status);
            Assert.Equal(ProfileOutcome.Completed, p.Outcome);
        });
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
        Assert.Null(profile.Status);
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

        Assert.False(response.Headers.Contains(TokenHeader));
        Assert.Empty(app.History.Snapshot());
    }

    [Fact]
    public void Using_the_profiler_without_adding_its_services_fails_with_a_clear_message()
    {
        var app = WebApplication.CreateSlimBuilder().Build();

        var error = Assert.Throws<InvalidOperationException>(() => app.UseQueryProfiler());

        Assert.Contains("AddQueryProfiler", error.Message);
    }
}
