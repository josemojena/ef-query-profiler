using EFQueryProfiler.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;

namespace EFQueryProfiler.Tests.Samples;

public sealed class TerminalTests(PostgresFixture postgres)
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task With_logging_on_the_loop_prints_its_n_plus_one_and_the_projection_prints_no_warning()
    {
        var (output, _) = await RunAsync(log: "1", "/lab/nplus1", "/lab/fixed");

        var lines = output.Split(Environment.NewLine, StringSplitOptions.RemoveEmptyEntries);
        Assert.True(lines.Length == 4, output);
        // The sample migrates and seeds before it listens.
        Assert.Matches(@"^\[ef-query-profiler\] startup MinimalApi · \d+ queries · [\d.]+ ms in db · \d+ operations · [\d.]+ ms · [0-9a-f]{6}$", lines[0]);
        Assert.Matches(@"^\[ef-query-profiler\] GET /lab/nplus1 200 · 7 queries · [\d.]+ ms in db · 7 operations · 1 warning · [\d.]+ ms · [0-9a-f]{6}$", lines[1]);
        // Line 18 is the loop's query in samples/Shared/Lab/UserPostsQueries.cs.
        Assert.Equal("  N+1        Posts.ToListAsync, 6 times  samples/Shared/Lab/UserPostsQueries.cs:18  → projection: 1 query instead of 7", lines[2]);
        Assert.Matches(@"^\[ef-query-profiler\] GET /lab/fixed 200 · 1 query · [\d.]+ ms in db · 1 operation · [\d.]+ ms · [0-9a-f]{6}$", lines[3]);
    }

    [Fact]
    public async Task Without_logging_nothing_is_printed()
    {
        var (output, _) = await RunAsync(log: null, "/lab/nplus1");

        Assert.Empty(output);
    }

    private async Task<(string Output, int Requests)> RunAsync(string? log, params string[] urls)
    {
        var output = new StringWriter();
        await using var factory = new WebApplicationFactory<Program>().WithDatabase(postgres).WithWebHostBuilder(host =>
        {
            host.UseSetting("EF_QUERY_PROFILER_LOG", log);
            host.ConfigureTestServices(services =>
                services.Configure<QueryProfilerOptions>(options =>
                {
                    options.Output = output;
                    // A cold database can push a first query past 100 ms; these tests are about N+1.
                    options.SlowQueryMs = 60_000;
                }));
        });
        var client = factory.CreateClient();
        foreach (var url in urls)
            (await client.GetAsync(url, Ct)).EnsureSuccessStatusCode();
        return (output.ToString(), urls.Length);
    }
}
