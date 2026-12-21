using System.Net.Http.Json;
using System.Text.Json;
using EFQueryProfiler.Capture;
using EFQueryProfiler.Tests.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;

namespace EFQueryProfiler.Tests.Capture;

public sealed class PageCallsTests
{
    private const string ParentHeader = QueryProfilerMiddleware.ParentHeader;
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task The_page_learns_its_token_from_Server_Timing_next_to_the_app_own_entries()
    {
        await using var app = await ProfiledApp.StartAsync(web => web.MapGet("/page", (HttpContext http) =>
        {
            http.Response.Headers.Append("Server-Timing", "render;dur=3");
            return "ok";
        }));

        var response = await app.Client.GetAsync("/page", Ct);

        var token = Assert.Single(response.Headers.GetValues(QueryProfilerMiddleware.TokenHeader));
        Assert.Equal(["render;dur=3", $"ef-query-profiler;desc=\"{token}\""], response.Headers.GetValues("Server-Timing"));
    }

    [Theory]
    [InlineData("a1b2c3", "a1b2c3")]
    [InlineData("A1B2C3", null)]
    [InlineData("a1b2c", null)]
    [InlineData("a1b2c3d", null)]
    [InlineData("a1b2c3, d4e5f6", null)]
    [InlineData("<b>hi", null)]
    public async Task A_call_hangs_under_the_page_it_names_when_the_name_is_a_token(string header, string? parent)
    {
        await using var app = await ProfiledApp.StartAsync(web => web.MapGet("/data", () => "ok"));
        using var request = new HttpRequestMessage(HttpMethod.Get, "/data");
        request.Headers.TryAddWithoutValidation(ParentHeader, header);

        var response = await app.Client.SendAsync(request, Ct);

        var token = Assert.Single(response.Headers.GetValues(QueryProfilerMiddleware.TokenHeader));
        Assert.Equal(parent, (await app.WaitForProfileAsync(token)).ParentToken);
    }

    [Fact]
    public async Task Two_values_of_the_header_name_no_page()
    {
        await using var app = await ProfiledApp.StartAsync(web => web.MapGet("/data", () => "ok"));
        using var request = new HttpRequestMessage(HttpMethod.Get, "/data");
        request.Headers.Add(ParentHeader, ["a1b2c3", "d4e5f6"]);

        var response = await app.Client.SendAsync(request, Ct);

        var token = Assert.Single(response.Headers.GetValues(QueryProfilerMiddleware.TokenHeader));
        Assert.Null((await app.WaitForProfileAsync(token)).ParentToken);
    }

    [Fact]
    public async Task Calls_that_finish_in_reverse_order_still_hang_under_their_page()
    {
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        await using var app = await ProfiledApp.StartAsync(web =>
        {
            web.MapGet("/", () => "page");
            web.MapGet("/slow", async () => { await release.Task; return "slow"; });
            web.MapGet("/fast", () => "fast");
        });
        using var navigation = new HttpRequestMessage(HttpMethod.Get, "/") { Headers = { { "Accept", "text/html" } } };
        var page = Assert.Single((await app.Client.SendAsync(navigation, Ct)).Headers.GetValues(QueryProfilerMiddleware.TokenHeader));

        var slow = app.Client.SendAsync(Call("/slow", page), Ct);
        await app.Client.SendAsync(Call("/fast", page), Ct);
        release.SetResult();
        await slow;

        var calls = await app.Client.GetFromJsonAsync<JsonElement>($"/_profiler/api/profiles?parent={page}", Ct);
        Assert.Equal(["/slow", "/fast"], calls.EnumerateArray().Select(c => c.GetProperty("request").GetProperty("url").GetString()));
    }

    private static HttpRequestMessage Call(string path, string page) => new(HttpMethod.Get, path) { Headers = { { ParentHeader, page } } };
}
