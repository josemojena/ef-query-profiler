using System.Diagnostics;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Samples.Shared.Data;
using Samples.Shared.Lab;
using Samples.Shared.Users;

namespace EFQueryProfiler.LoadTest;

public static class LoadRun
{
    public static async Task PrepareDatabaseAsync(string connectionString)
    {
        var services = new ServiceCollection().AddSampleDatabase(connectionString).BuildServiceProvider();
        await services.MigrateSampleDatabaseAsync();
    }

    public static async Task<LoadResult> RunAsync(LoadMode mode, LoadSettings settings)
    {
        await using var app = Build(mode, settings.ConnectionString);
        await app.StartAsync();
        var address = app.Services.GetRequiredService<IServer>().Features.GetRequiredFeature<IServerAddressesFeature>().Addresses.Single();

        using var client = new HttpClient(new SocketsHttpHandler { MaxConnectionsPerServer = settings.Concurrency }) { BaseAddress = new Uri(address) };
        using var panel = new CancellationTokenSource();
        var listening = mode == LoadMode.Full ? ListenAsync(client, panel.Token) : Task.CompletedTask;

        await SendAsync(client, settings.Warmup, settings.Concurrency);
        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);

        var allocated = GC.GetTotalAllocatedBytes(precise: true);
        var clock = Stopwatch.StartNew();
        var latencies = await SendAsync(client, settings.Requests, settings.Concurrency);
        var elapsed = clock.Elapsed;
        allocated = GC.GetTotalAllocatedBytes(precise: true) - allocated;

        GC.Collect(2, GCCollectionMode.Forced, blocking: true, compacting: true);
        GC.WaitForPendingFinalizers();
        var heap = GC.GetTotalMemory(forceFullCollection: true);
        using var process = Process.GetCurrentProcess();

        await panel.CancelAsync();
        await listening;
        await app.StopAsync();

        Array.Sort(latencies);
        return new LoadResult(
            mode,
            settings.Requests,
            Percentile(latencies, 0.50),
            Percentile(latencies, 0.95),
            Percentile(latencies, 0.99),
            settings.Requests / elapsed.TotalSeconds,
            allocated / (double)settings.Requests / 1024,
            heap / 1024d / 1024,
            process.WorkingSet64 / 1024d / 1024);
    }

    private static WebApplication Build(LoadMode mode, string connectionString)
    {
        var builder = WebApplication.CreateBuilder(new WebApplicationOptions { EnvironmentName = Environments.Development });
        builder.WebHost.UseUrls("http://127.0.0.1:0");
        builder.Logging.ClearProviders();
        builder.Services.AddSampleDatabase(connectionString);
        if (mode != LoadMode.Off)
            builder.Services.AddQueryProfiler(options => options.CaptureOrigin = mode == LoadMode.Full);

        var app = builder.Build();
        if (mode != LoadMode.Off)
            app.UseQueryProfiler();
        // A typical read, and a page with its own small loop: the same data and requests in every mode.
        app.MapGet("/users/{id:int}", (int id, IUserDirectory users, CancellationToken ct) => users.FindAsync(id, ct));
        app.MapGet("/feed", (AppDbContext db, CancellationToken ct) => UserPostsQueries.ProjectionAsync(db, ct));
        return app;
    }

    private static async Task<double[]> SendAsync(HttpClient client, int count, int concurrency)
    {
        var latencies = new double[count];
        await Parallel.ForAsync(0, count, new ParallelOptions { MaxDegreeOfParallelism = concurrency }, async (i, ct) =>
        {
            var started = Stopwatch.GetTimestamp();
            using var response = await client.GetAsync(i % 2 == 0 ? $"/users/{i % 6 + 1}" : "/feed", ct);
            response.EnsureSuccessStatusCode();
            await response.Content.LoadIntoBufferAsync(ct);
            latencies[i] = Stopwatch.GetElapsedTime(started).TotalMilliseconds;
        });
        return latencies;
    }

    // The panel's live stream, read for the whole run as an open tab would.
    private static async Task ListenAsync(HttpClient client, CancellationToken ct)
    {
        try
        {
            using var response = await client.GetAsync("/_profiler/api/stream", HttpCompletionOption.ResponseHeadersRead, ct);
            response.EnsureSuccessStatusCode();
            await using var stream = await response.Content.ReadAsStreamAsync(ct);
            var buffer = new byte[16 * 1024];
            while (await stream.ReadAsync(buffer, ct) > 0)
            {
            }
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested)
        {
        }
    }

    private static double Percentile(double[] sorted, double p) => sorted[Math.Min(sorted.Length - 1, (int)Math.Ceiling(p * sorted.Length) - 1)];
}
