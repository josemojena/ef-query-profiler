using EFQueryProfiler.Storage;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace EFQueryProfiler.Tests.Infrastructure;

public sealed class ProfiledApp : IAsyncDisposable
{
    private readonly WebApplication _app;

    private ProfiledApp(WebApplication app) => _app = app;

    public HttpClient Client => _app.GetTestClient();

    public TestServer Server => _app.GetTestServer();

    public IServiceProvider Services => _app.Services;

    public Task<HttpContext> SendAsync(Action<HttpContext> configure) =>
        _app.GetTestServer().SendAsync(configure, TestContext.Current.CancellationToken);

    internal ProfileHistory History => _app.Services.GetRequiredService<ProfileHistory>();

    public static async Task<ProfiledApp> StartAsync(
        Action<WebApplication> map,
        string environment = "Development",
        Dictionary<string, string?>? settings = null,
        Action<IServiceCollection>? services = null,
        Action<WebApplication>? first = null)
    {
        var builder = WebApplication.CreateSlimBuilder(new WebApplicationOptions { EnvironmentName = environment });
        builder.WebHost.UseTestServer();
        builder.Configuration.AddInMemoryCollection(settings ?? []);
        builder.Services.AddQueryProfiler();
        services?.Invoke(builder.Services);

        var app = builder.Build();
        first?.Invoke(app);
        app.UseQueryProfiler();
        map(app);
        await app.StartAsync(TestContext.Current.CancellationToken);
        return new ProfiledApp(app);
    }

    internal async Task<Profile> WaitForProfileAsync(string token)
    {
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        while (true)
        {
            if (History.Snapshot().SingleOrDefault(p => p.Token == token) is { } profile)
                return profile;
            await Task.Delay(10, timeout.Token);
        }
    }

    public ValueTask DisposeAsync() => _app.DisposeAsync();
}
