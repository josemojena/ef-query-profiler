using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using EFQueryProfiler.Capture;
using EFQueryProfiler.Storage;
using EFQueryProfiler.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Samples.Shared.Users;

namespace EFQueryProfiler.Tests.Samples;

public abstract class UsersApiTests<TEntryPoint>(WebApplicationFactory<TEntryPoint> factory, PostgresFixture postgres)
    where TEntryPoint : class
{
    private readonly WebApplicationFactory<TEntryPoint> _app = factory.WithDatabase(postgres);
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    protected abstract string? ExpectedHandler { get; }

    [Fact]
    public async Task Each_request_is_profiled_with_its_route_template()
    {
        var response = await _app.CreateClient().GetAsync("/users/1", Ct);

        var token = Assert.Single(response.Headers.GetValues(QueryProfilerMiddleware.TokenHeader));
        var profile = Assert.Single(_app.Services.GetRequiredService<ProfileHistory>().Snapshot(), p => p.Token == token);
        Assert.Equal("/users/{id:int}", profile.Request.Route);
        Assert.Equal(ExpectedHandler, profile.Request.Handler);
        Assert.Equal(200, profile.Response?.Status);
    }

    [Fact]
    public async Task The_profiler_api_lists_the_request()
    {
        var client = _app.CreateClient();
        var token = Assert.Single((await client.GetAsync("/users/1", Ct)).Headers.GetValues(QueryProfilerMiddleware.TokenHeader));

        var profiles = await client.GetFromJsonAsync<JsonElement>("/_profiler/api/profiles", Ct);

        Assert.Contains(profiles.EnumerateArray(), p => p.GetProperty("token").GetString() == token);
    }

    [Fact]
    public async Task Existing_user_returns_200_with_the_user()
    {
        var response = await _app.CreateClient().GetAsync("/users/1", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal(new UserDto(1, "Ada Lovelace"), await response.Content.ReadFromJsonAsync<UserDto>(Ct));
    }

    [Fact]
    public async Task Missing_user_returns_404()
    {
        var response = await _app.CreateClient().GetAsync("/users/999", Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Users_come_from_the_registered_directory()
    {
        var client = _app
            .WithWebHostBuilder(host => host.ConfigureTestServices(services =>
                services.AddScoped<IUserDirectory>(_ => new InMemoryUserDirectory([new(7, "Grace Hopper")]))))
            .CreateClient();

        var user = await client.GetFromJsonAsync<UserDto>("/users/7", Ct);

        Assert.Equal(new UserDto(7, "Grace Hopper"), user);
    }

    [Fact]
    public async Task Health_returns_200()
    {
        var response = await _app.CreateClient().GetAsync("/health", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
