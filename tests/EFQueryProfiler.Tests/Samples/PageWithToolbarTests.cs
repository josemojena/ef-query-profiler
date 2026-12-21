extern alias ControllersApiSample;

using System.Net.Http.Json;
using System.Text.Json;
using EFQueryProfiler.Capture;
using EFQueryProfiler.Tests.Infrastructure;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using ControllersProgram = ControllersApiSample::Program;

namespace EFQueryProfiler.Tests.Samples;

public sealed class PageWithToolbarTests(WebApplicationFactory<ControllersProgram> factory, PostgresFixture postgres)
    : IClassFixture<WebApplicationFactory<ControllersProgram>>
{
    private const string Toolbar = """<script src="/_profiler/toolbar.js"></script>""";
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Each_navigation_groups_the_calls_its_page_makes()
    {
        var client = factory.WithDatabase(postgres).CreateClient();

        var first = await NavigateAsync(client);
        var second = await NavigateAsync(client);

        Assert.NotEqual(first.Page, second.Page);
        foreach (var (page, html) in new[] { first, second })
        {
            Assert.Contains(Toolbar, html);
            await Task.WhenAll(client.SendAsync(Call("/lab/nplus1", page), Ct), client.SendAsync(Call("/lab/fixed", page), Ct));

            var calls = await client.GetFromJsonAsync<JsonElement>($"/_profiler/api/profiles?parent={page}", Ct);

            Assert.Equal(["/lab/fixed", "/lab/nplus1"], calls.EnumerateArray().Select(c => c.GetProperty("request").GetProperty("url").GetString()).Order());
            Assert.Equal(8, calls.EnumerateArray().Sum(c => c.GetProperty("summary").GetProperty("queryCount").GetInt32()));
        }
    }

    [Theory]
    [InlineData("Production", null)]
    [InlineData("Development", "1")]
    public async Task Outside_development_or_switched_off_the_page_has_no_toolbar_and_no_token(string environment, string? disabled)
    {
        var client = factory.WithDatabase(postgres)
            .WithWebHostBuilder(host => host.UseEnvironment(environment).UseSetting("EF_QUERY_PROFILER_DISABLED", disabled))
            .CreateClient();
        using var navigation = new HttpRequestMessage(HttpMethod.Get, "/") { Headers = { { "Accept", "text/html" } } };

        var response = await client.SendAsync(navigation, Ct);

        Assert.DoesNotContain("_profiler", await response.Content.ReadAsStringAsync(Ct));
        Assert.False(response.Headers.Contains("Server-Timing"));
        Assert.False(response.Headers.Contains(QueryProfilerMiddleware.TokenHeader));
    }

    private static async Task<(string Page, string Html)> NavigateAsync(HttpClient client)
    {
        using var navigation = new HttpRequestMessage(HttpMethod.Get, "/") { Headers = { { "Accept", "text/html" } } };
        var response = await client.SendAsync(navigation, Ct);
        return (Assert.Single(response.Headers.GetValues(QueryProfilerMiddleware.TokenHeader)), await response.Content.ReadAsStringAsync(Ct));
    }

    private static HttpRequestMessage Call(string path, string page) =>
        new(HttpMethod.Get, path) { Headers = { { QueryProfilerMiddleware.ParentHeader, page } } };
}
