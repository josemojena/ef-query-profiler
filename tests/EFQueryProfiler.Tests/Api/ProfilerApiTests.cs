using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EFQueryProfiler.Api;
using EFQueryProfiler.Capture;
using EFQueryProfiler.Tests.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace EFQueryProfiler.Tests.Api;

public sealed class ProfilerApiTests
{
    private const string Profiles = "/_profiler/api/profiles";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_list_has_summaries_newest_first_and_is_never_cached()
    {
        await using var app = await StartAsync();
        for (var id = 1; id <= 3; id++)
            await app.Client.GetAsync($"/items/{id}", Ct);

        var response = await app.Client.GetAsync(Profiles, Ct);
        var items = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).EnumerateArray().ToList();

        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        Assert.Equal(["/items/3", "/items/2", "/items/1"], items.Select(i => i.GetProperty("request").GetProperty("url").GetString()));
        Assert.All(items, item =>
        {
            Assert.False(item.TryGetProperty("queries", out _));
            Assert.Equal(0, item.GetProperty("warningCount").GetInt32());
        });
    }

    [Theory]
    [InlineData("?limit=2", 2)]
    [InlineData("?route=/items/{id:int}", 2)]
    [InlineData("?url=/items/1", 1)]
    [InlineData("?kind=document", 1)]
    [InlineData("?status=404", 1)]
    public async Task The_list_can_be_filtered(string query, int expected)
    {
        await using var app = await StartAsync();
        await app.Client.GetAsync("/items/1", Ct);
        using var page = new HttpRequestMessage(HttpMethod.Get, "/items/2") { Headers = { { "Accept", "text/html" } } };
        await app.Client.SendAsync(page, Ct);
        await app.Client.GetAsync("/missing", Ct);

        var items = await app.Client.GetFromJsonAsync<JsonElement>(Profiles + query, Ct);

        Assert.Equal(expected, items.GetArrayLength());
    }

    [Theory]
    [InlineData("?limit=0")]
    [InlineData("?limit=101")]
    [InlineData("?limit=many")]
    [InlineData("?kind=worker")]
    public async Task Invalid_filters_are_rejected(string query)
    {
        await using var app = await StartAsync();

        var response = await app.Client.GetAsync(Profiles + query, Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task A_profile_is_202_while_running_200_once_finished_and_404_when_unknown()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var running = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var app = await StartAsync(web => web.MapGet("/slow", async (ProfileContext profiles) =>
        {
            running.TrySetResult(profiles.Current!.Token);
            await release.Task;
        }));

        var slow = app.Client.GetAsync("/slow", Ct);
        var token = await running.Task.WaitAsync(TimeSpan.FromSeconds(5), Ct);
        var whileRunning = await app.Client.GetAsync($"{Profiles}/{token}", Ct);
        release.SetResult();
        await slow;
        var finished = await app.Client.GetAsync($"{Profiles}/{token}", Ct);
        var unknown = await app.Client.GetAsync($"{Profiles}/000000", Ct);

        Assert.Equal(HttpStatusCode.Accepted, whileRunning.StatusCode);
        Assert.Equal(HttpStatusCode.OK, finished.StatusCode);
        Assert.Equal(token, (await finished.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("token").GetString());
        Assert.Equal(HttpStatusCode.NotFound, unknown.StatusCode);
    }

    [Fact]
    public async Task Clearing_needs_the_profiler_header()
    {
        await using var app = await StartAsync();
        await app.Client.GetAsync("/items/1", Ct);

        var withoutHeader = await app.Client.DeleteAsync(Profiles, Ct);
        var keptAfterRefusal = app.History.Snapshot().Count;
        using var request = new HttpRequestMessage(HttpMethod.Delete, Profiles) { Headers = { { LocalOnlyFilter.ActionHeader, "1" } } };
        var withHeader = await app.Client.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.Forbidden, withoutHeader.StatusCode);
        Assert.Equal(1, keptAfterRefusal);
        Assert.Equal(HttpStatusCode.NoContent, withHeader.StatusCode);
        Assert.Empty(app.History.Snapshot());
    }

    [Theory]
    [InlineData("Host", "evil.example", HttpStatusCode.NotFound)]
    [InlineData("X-Forwarded-For", "203.0.113.5", HttpStatusCode.NotFound)]
    [InlineData("Origin", "http://evil.example", HttpStatusCode.Forbidden)]
    public async Task Another_site_gets_no_data_and_cannot_clear(string header, string value, HttpStatusCode expected)
    {
        await using var app = await StartAsync();
        await app.Client.GetAsync("/items/1", Ct);

        foreach (var method in new[] { HttpMethod.Get, HttpMethod.Delete })
        {
            using var request = new HttpRequestMessage(method, Profiles) { Headers = { { LocalOnlyFilter.ActionHeader, "1" } } };
            request.Headers.TryAddWithoutValidation(header, value);
            if (header == "Host")
                request.Headers.Host = value;

            var response = await app.Client.SendAsync(request, Ct);

            Assert.Equal(expected, response.StatusCode);
        }
        Assert.Single(app.History.Snapshot());
    }

    [Fact]
    public async Task A_remote_address_gets_nothing()
    {
        await using var app = await StartAsync();

        var context = await app.SendAsync(http =>
        {
            http.Request.Path = Profiles;
            http.Connection.RemoteIpAddress = IPAddress.Parse("203.0.113.5");
        });

        Assert.Equal(StatusCodes.Status404NotFound, context.Response.StatusCode);
    }

    [Fact]
    public async Task Stats_add_up_the_kept_profiles_and_meta_describes_the_contract()
    {
        await using var app = await StartAsync();
        await app.Client.GetAsync("/items/1", Ct);
        await app.Client.GetAsync("/items/1", Ct);

        var stats = await app.Client.GetFromJsonAsync<JsonElement>("/_profiler/api/stats", Ct);
        var meta = await app.Client.GetFromJsonAsync<JsonElement>("/_profiler/api/meta", Ct);

        Assert.Equal(2, stats.GetProperty("profiles").GetInt32());
        Assert.Equal(2, stats.GetProperty("kinds").GetProperty("api").GetInt32());
        var route = Assert.Single(stats.GetProperty("routes").EnumerateArray());
        Assert.Equal(2, route.GetProperty("requests").GetInt32());
        Assert.Equal(1, meta.GetProperty("schemaVersion").GetInt32());
        Assert.Equal(100, meta.GetProperty("slowQueryMs").GetDouble());
        Assert.Equal(5, meta.GetProperty("nPlusOneThreshold").GetInt32());
    }

    private static Task<ProfiledApp> StartAsync(Action<WebApplication>? map = null) =>
        ProfiledApp.StartAsync(web =>
        {
            web.MapGet("/items/{id:int}", (int id) => id);
            map?.Invoke(web);
        });
}
