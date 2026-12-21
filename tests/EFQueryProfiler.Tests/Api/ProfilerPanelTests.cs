using System.Net;
using EFQueryProfiler.Tests.Infrastructure;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.DependencyInjection;

namespace EFQueryProfiler.Tests.Api;

public sealed class ProfilerPanelTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Theory]
    [InlineData("/_profiler")]
    [InlineData("/_profiler/")]
    [InlineData("/_profiler/stats")]
    [InlineData("/_profiler/0a9f3c")]
    public async Task Every_page_of_the_panel_is_the_same_shell(string path)
    {
        await using var app = await ProfiledApp.StartAsync(_ => { });

        var response = await app.Client.GetAsync(path, Ct);
        var html = await response.Content.ReadAsStringAsync(Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/html", response.Content.Headers.ContentType?.MediaType);
        Assert.Contains("""<query-profiler-page data-base="/_profiler"></query-profiler-page>""", html);
        Assert.Contains("""<script type="module" src="/_profiler/ui.js"></script>""", html);
        Assert.Equal("no-store", response.Headers.CacheControl?.ToString());
        Assert.Contains("frame-ancestors 'none'", response.Headers.GetValues("Content-Security-Policy").Single());
        Assert.Empty(app.History.Snapshot());
    }

    [Theory]
    [InlineData("/_profiler/0A9F3C")]
    [InlineData("/_profiler/0a9f3z")]
    [InlineData("/_profiler/0a9f3c1")]
    public async Task Anything_else_under_the_panel_is_not_found(string path)
    {
        await using var app = await ProfiledApp.StartAsync(_ => { });

        var response = await app.Client.GetAsync(path, Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Theory]
    [InlineData("ui.js")]
    [InlineData("toolbar.js")]
    public async Task The_scripts_are_the_bundles_built_from_ui(string name)
    {
        await using var app = await ProfiledApp.StartAsync(_ => { });

        var response = await app.Client.GetAsync("/_profiler/" + name, Ct);
        var script = await response.Content.ReadAsByteArrayAsync(Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("text/javascript", response.Content.Headers.ContentType?.MediaType);
        Assert.Equal("nosniff", response.Headers.GetValues("X-Content-Type-Options").Single());
        var bundle = Path.Combine(AppContext.BaseDirectory, "../../../../../src/EFQueryProfiler/Ui", name);
        Assert.Equal(await File.ReadAllBytesAsync(bundle, Ct), script);
    }

    [Theory]
    [InlineData("/_profiler")]
    [InlineData("/_profiler/ui.js")]
    public async Task Another_host_does_not_find_the_panel(string path)
    {
        await using var app = await ProfiledApp.StartAsync(_ => { });
        using var request = new HttpRequestMessage(HttpMethod.Get, path) { Headers = { Host = "evil.example" } };

        var response = await app.Client.SendAsync(request, Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task The_panel_follows_the_base_path()
    {
        await using var app = await ProfiledApp.StartAsync(_ => { }, services: services =>
            services.Configure<QueryProfilerOptions>(options => options.BasePath = "/debug/sql"));

        var html = await app.Client.GetStringAsync("/debug/sql/stats", Ct);
        var script = await app.Client.GetAsync("/debug/sql/ui.js", Ct);

        Assert.Contains("""data-base="/debug/sql">""", html);
        Assert.Contains("""src="/debug/sql/ui.js">""", html);
        Assert.Equal(HttpStatusCode.OK, script.StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await app.Client.GetAsync("/_profiler", Ct)).StatusCode);
    }

    [Theory]
    [InlineData("/app/_profiler")]
    [InlineData("/app/_profiler/0a9f3c")]
    public async Task Under_a_path_base_the_panel_loads_everything_through_it(string path)
    {
        await using var app = await ProfiledApp.StartAsync(_ => { }, first: web =>
        {
            web.UsePathBase("/app");
            web.UseRouting();
        });

        var html = await app.Client.GetStringAsync(path, Ct);
        var script = await app.Client.GetAsync("/app/_profiler/ui.js", Ct);

        Assert.Contains("""data-base="/app/_profiler">""", html);
        Assert.Contains("""src="/app/_profiler/ui.js">""", html);
        Assert.Equal(HttpStatusCode.OK, script.StatusCode);
    }
}
