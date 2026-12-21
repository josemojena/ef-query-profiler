using BenchmarkDotNet.Attributes;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Samples.Shared.Data;
using Samples.Shared.Lab;

namespace EFQueryProfiler.Benchmarks;

public enum Mode
{
    Off,
    Capture,
    CaptureWithOrigin,
}

/// <summary>
/// What recording costs one unit of work, through the public API. SQLite in memory answers in
/// microseconds, so the profiler's share is as large here as it will ever be.
/// </summary>
[MemoryDiagnoser]
public class CaptureBenchmarks
{
    private SqliteConnection _connection = null!;
    private IHost _host = null!;

    [Params(Mode.Off, Mode.Capture, Mode.CaptureWithOrigin)]
    public Mode Mode { get; set; }

    [GlobalSetup]
    public void Setup()
    {
        _connection = new SqliteConnection("Data Source=:memory:");
        _connection.Open();

        var builder = Host.CreateApplicationBuilder(new HostApplicationBuilderSettings { EnvironmentName = Environments.Development });
        builder.Logging.ClearProviders();
        builder.Services.AddDbContext<AppDbContext>(db => db.UseSqlite(_connection));
        if (Mode != Mode.Off)
            builder.Services.AddQueryProfiler(options => options.CaptureOrigin = Mode == Mode.CaptureWithOrigin);
        _host = builder.Build();
        if (Mode != Mode.Off)
            _host.UseQueryProfiler();

        using var scope = _host.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
        db.Database.EnsureCreated();
        foreach (var name in (string[])["Ada Lovelace", "Alan Turing", "Grace Hopper", "Edsger Dijkstra", "Barbara Liskov", "Donald Knuth"])
        {
            var user = new User { Name = name };
            user.Posts.AddRange([new Post { Title = $"{name}, first post" }, new Post { Title = $"{name}, second post" }]);
            db.Users.Add(user);
        }
        db.SaveChanges();
    }

    [GlobalCleanup]
    public void Cleanup()
    {
        _host.Dispose();
        _connection.Dispose();
    }

    [Benchmark(Description = "1 query")]
    public Task<string> OneQuery() => RunAsync("one", db => db.Users.Where(u => u.Id == 1).Select(u => u.Name).SingleAsync());

    [Benchmark(Description = "7 queries, an N+1")]
    public Task<List<UserWithPosts>> Loop() => RunAsync("loop", db => UserPostsQueries.NPlusOneAsync(db, CancellationToken.None));

    private Task<T> RunAsync<T>(string name, Func<AppDbContext, Task<T>> work) =>
        Mode == Mode.Off
            ? WithoutProfilerAsync(work)
            : _host.Services.ProfileTaskAsync(name, (scope, _) => work(scope.GetRequiredService<AppDbContext>()), CancellationToken.None);

    private async Task<T> WithoutProfilerAsync<T>(Func<AppDbContext, Task<T>> work)
    {
        await using var scope = _host.Services.CreateAsyncScope();
        return await work(scope.ServiceProvider.GetRequiredService<AppDbContext>());
    }
}
