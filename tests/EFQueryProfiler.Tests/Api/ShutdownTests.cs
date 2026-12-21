using System.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace EFQueryProfiler.Tests.Api;

public sealed class ShutdownTests
{
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    // On Kestrel, not the test server: Kestrel is what waits for the responses still open as it stops.
    [Fact]
    public async Task Stopping_the_app_ends_an_open_panel_stream_instead_of_waiting_for_it()
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { EnvironmentName = "Development" });
        builder.WebHost.UseKestrel().UseUrls("http://127.0.0.1:0");
        builder.Services.AddQueryProfiler();
        builder.Services.Configure<HostOptions>(options => options.ShutdownTimeout = TimeSpan.FromSeconds(10));
        await using var app = builder.Build();
        app.UseQueryProfiler();
        await app.StartAsync(Ct);
        using var client = new HttpClient { BaseAddress = new Uri(app.Urls.First()) };
        using var stream = await client.GetAsync("/_profiler/api/stream", HttpCompletionOption.ResponseHeadersRead, Ct);
        stream.EnsureSuccessStatusCode();

        var started = Stopwatch.GetTimestamp();
        await app.StopAsync(Ct);
        var stopping = Stopwatch.GetElapsedTime(started);

        Assert.True(stopping < TimeSpan.FromSeconds(3), $"Stopping took {stopping}.");
    }
}
