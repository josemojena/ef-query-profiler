using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EFQueryProfiler.Api;
using EFQueryProfiler.Capture;
using EFQueryProfiler.Storage;
using EFQueryProfiler.Tests.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace EFQueryProfiler.Tests.Api;

public sealed class ProfileStreamTests
{
    private const string Stream = "/_profiler/api/stream";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Two_tabs_see_a_finished_profile_once_each()
    {
        await using var app = await StartAsync(new ProfileLimits { StreamHeartbeat = TimeSpan.FromMilliseconds(200) });
        await using var first = await SseClient.ConnectAsync(app.Client, Stream);
        await using var second = await SseClient.ConnectAsync(app.Client, Stream);
        var ready = await first.NextAsync("ready");
        await second.NextAsync("ready");

        var token = Assert.Single((await app.Client.GetAsync("/items/1", Ct)).Headers.GetValues(QueryProfilerMiddleware.TokenHeader));

        foreach (var tab in new[] { first, second })
        {
            var profile = await tab.NextAsync();
            var item = JsonDocument.Parse(profile.Data).RootElement;
            Assert.Equal("profile", profile.EventType);
            Assert.Equal(token, item.GetProperty("token").GetString());
            Assert.False(item.TryGetProperty("queries", out _));
            Assert.Equal(long.Parse(ready.EventId!) + 1, long.Parse(profile.EventId!));
            Assert.Equal("ping", (await tab.NextAsync()).EventType);
        }
    }

    [Fact]
    public async Task Clearing_the_history_is_announced()
    {
        await using var app = await StartAsync();
        await using var tab = await SseClient.ConnectAsync(app.Client, Stream);
        await tab.NextAsync("ready");

        using var clear = new HttpRequestMessage(HttpMethod.Delete, "/_profiler/api/profiles") { Headers = { { LocalOnlyFilter.ActionHeader, "1" } } };
        await app.Client.SendAsync(clear, Ct);

        Assert.Equal("clear", (await tab.NextAsync()).EventType);
    }

    [Fact]
    public async Task A_tab_that_stops_reading_slows_nothing_and_catches_up_from_the_history()
    {
        await using var app = await StartAsync(new ProfileLimits { StreamBuffer = 16 });
        await using var stalled = await SseClient.ConnectAsync(app.Client, Stream);
        var joined = long.Parse((await stalled.NextAsync("ready")).EventId!);

        await Task.Run(async () =>
        {
            for (var i = 0; i < 500; i++)
                (await app.Client.GetAsync($"/items/{i}", Ct)).EnsureSuccessStatusCode();
        }, Ct).WaitAsync(TimeSpan.FromSeconds(30), Ct);

        var seen = new List<long>();
        while (seen.Count == 0 || seen[^1] < joined + 500)
            seen.Add(long.Parse((await stalled.NextAsync("profile")).EventId!));
        var history = await app.Client.GetFromJsonAsync<JsonElement>("/_profiler/api/profiles?limit=100", Ct);

        Assert.Contains(seen.Zip(seen.Skip(1)), pair => pair.Second - pair.First > 1);
        Assert.Equal(
            app.History.Snapshot().Select(p => p.Token),
            history.EnumerateArray().Select(p => p.GetProperty("token").GetString()));
    }

    [Fact]
    public async Task Closing_every_tab_leaves_no_subscriber()
    {
        await using var app = await StartAsync();
        var events = app.Services.GetRequiredService<ProfileEvents>();
        var first = await SseClient.ConnectAsync(app.Client, Stream);
        var second = await SseClient.ConnectAsync(app.Client, Stream);
        await first.NextAsync("ready");
        await second.NextAsync("ready");
        Assert.Equal(2, events.Subscribers);

        await first.DisposeAsync();
        await second.DisposeAsync();

        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (events.Subscribers > 0)
            await Task.Delay(10, timeout.Token);
    }

    [Fact]
    public async Task Past_the_client_limit_the_stream_is_refused()
    {
        await using var app = await StartAsync(new ProfileLimits { StreamClients = 1 });
        await using var first = await SseClient.ConnectAsync(app.Client, Stream);
        await first.NextAsync("ready");

        var second = await app.Client.GetAsync(Stream, HttpCompletionOption.ResponseHeadersRead, Ct);

        Assert.Equal(HttpStatusCode.ServiceUnavailable, second.StatusCode);
    }

    private static Task<ProfiledApp> StartAsync(ProfileLimits? limits = null) =>
        ProfiledApp.StartAsync(
            web => web.MapGet("/items/{id:int}", (int id) => id),
            services: services =>
            {
                if (limits is not null)
                    services.AddSingleton(limits);
            });
}
