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

public sealed class CrossOriginTests
{
    private const string Spa = "http://localhost:5173";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task A_page_the_server_did_not_render_gets_a_profile_without_its_query_string()
    {
        await using var app = await ProfiledApp.StartAsync(_ => { });

        var response = await app.Client.SendAsync(OpenPage("""{"url": "/users/1?tab=posts#top"}"""), Ct);
        var token = (await response.Content.ReadFromJsonAsync<JsonElement>(Ct)).GetProperty("token").GetString()!;

        var page = Assert.Single(app.History.Snapshot());
        Assert.Equal(token, page.Token);
        Assert.Equal(ProfileKind.Document, page.Kind);
        Assert.Equal(new RequestInfo("GET", "/users/1", null, null), page.Request);
        Assert.Equal("browser", page.Framework.Name);
        Assert.Empty(page.Queries);
    }

    [Theory]
    [InlineData("""{"url": "users"}""")]
    [InlineData("""{"url": "//evil.example/"}""")]
    [InlineData("""{"url": "https://evil.example/"}""")]
    [InlineData("""{}""")]
    [InlineData("""not json""")]
    public async Task A_page_needs_a_path(string body)
    {
        await using var app = await ProfiledApp.StartAsync(_ => { });

        var response = await app.Client.SendAsync(OpenPage(body), Ct);

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Empty(app.History.Snapshot());
    }

    [Fact]
    public async Task Opening_a_page_needs_the_profiler_header()
    {
        await using var app = await ProfiledApp.StartAsync(_ => { });
        var request = OpenPage("""{"url": "/"}""");
        request.Headers.Remove(LocalOnlyFilter.ActionHeader);

        var response = await app.Client.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
        Assert.Empty(app.History.Snapshot());
    }

    [Fact]
    public async Task A_local_origin_passes_the_preflight_and_reads_the_answers()
    {
        await using var app = await ProfiledApp.StartAsync(_ => { });

        var preflight = await app.Client.SendAsync(Preflight("/_profiler/api/pages", Spa, "POST", "x-query-profiler, content-type"), Ct);
        using var read = new HttpRequestMessage(HttpMethod.Get, "/_profiler/api/profiles") { Headers = { { "Origin", Spa } } };
        var answer = await app.Client.SendAsync(read, Ct);

        Assert.Equal(HttpStatusCode.NoContent, preflight.StatusCode);
        Assert.Equal(Spa, Assert.Single(preflight.Headers.GetValues("Access-Control-Allow-Origin")));
        Assert.Contains("POST", preflight.Headers.GetValues("Access-Control-Allow-Methods").Single());
        Assert.Contains(LocalOnlyFilter.ActionHeader, preflight.Headers.GetValues("Access-Control-Allow-Headers").Single());
        Assert.Equal(Spa, Assert.Single(answer.Headers.GetValues("Access-Control-Allow-Origin")));
        Assert.Contains("Origin", answer.Headers.Vary);
        Assert.Empty(app.History.Snapshot());
    }

    [Fact]
    public async Task Another_site_gets_no_preflight_and_no_cors_headers()
    {
        await using var app = await ProfiledApp.StartAsync(_ => { });

        var preflight = await app.Client.SendAsync(Preflight("/_profiler/api/profiles", "https://evil.example", "DELETE", "x-query-profiler"), Ct);

        Assert.Equal(HttpStatusCode.Forbidden, preflight.StatusCode);
        Assert.False(preflight.Headers.Contains("Access-Control-Allow-Origin"));
    }

    [Fact]
    public async Task The_app_preflights_are_not_profiled()
    {
        await using var app = await ProfiledApp.StartAsync(web => web.MapGet("/data", () => "ok"));

        await app.Client.SendAsync(Preflight("/data", Spa, "GET", "x-debug-parent"), Ct);

        Assert.Empty(app.History.Snapshot());
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task The_app_policy_lets_another_origin_tag_its_calls_and_read_their_tokens(bool anyHeader)
    {
        await using var app = await ProfiledApp.StartAsync(
            web =>
            {
                web.UseCors();
                web.MapGet("/data", () => "ok");
            },
            services: services => services.AddCors(cors => cors.AddDefaultPolicy(policy =>
            {
                policy.WithOrigins(Spa);
                if (anyHeader)
                    policy.AllowAnyHeader();
                policy.WithQueryProfilerHeaders();
            })));

        var preflight = await app.Client.SendAsync(Preflight("/data", Spa, "GET", "x-debug-parent, x-app-header"), Ct);
        using var call = new HttpRequestMessage(HttpMethod.Get, "/data") { Headers = { { "Origin", Spa }, { QueryProfilerMiddleware.ParentHeader, "a1b2c3" } } };
        var answer = await app.Client.SendAsync(call, Ct);

        var allowed = preflight.Headers.TryGetValues("Access-Control-Allow-Headers", out var headers) ? string.Join(",", headers) : "";
        Assert.Contains("x-debug-parent", allowed, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(anyHeader, allowed.Contains("x-app-header", StringComparison.OrdinalIgnoreCase));
        Assert.Contains(QueryProfilerMiddleware.TokenHeader, answer.Headers.GetValues("Access-Control-Expose-Headers").Single());
    }

    private static HttpRequestMessage OpenPage(string body) => new(HttpMethod.Post, "/_profiler/api/pages")
    {
        Headers = { { LocalOnlyFilter.ActionHeader, "1" } },
        Content = new StringContent(body, System.Text.Encoding.UTF8, "application/json"),
    };

    private static HttpRequestMessage Preflight(string path, string origin, string method, string headers) => new(HttpMethod.Options, path)
    {
        Headers =
        {
            { "Origin", origin },
            { "Access-Control-Request-Method", method },
            { "Access-Control-Request-Headers", headers },
        },
    };
}
