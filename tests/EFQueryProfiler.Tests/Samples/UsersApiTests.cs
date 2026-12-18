using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Samples.Shared.Users;

namespace EFQueryProfiler.Tests.Samples;

public abstract class UsersApiTests<TEntryPoint>(WebApplicationFactory<TEntryPoint> factory)
    where TEntryPoint : class
{
    private readonly HttpClient _client = factory.CreateClient();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    [Fact]
    public async Task Existing_user_returns_200_with_the_user()
    {
        var response = await _client.GetAsync("/users/1", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var user = await response.Content.ReadFromJsonAsync<UserDto>(Ct);
        Assert.Equal(new UserDto(1, "Ada Lovelace"), user);
    }

    [Fact]
    public async Task Missing_user_returns_404()
    {
        var response = await _client.GetAsync("/users/999", Ct);

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
    }

    [Fact]
    public async Task Users_come_from_the_registered_directory()
    {
        var client = factory
            .WithWebHostBuilder(host => host.ConfigureTestServices(services =>
                services.AddSingleton<IUserDirectory>(
                    new InMemoryUserDirectory([new(7, "Grace Hopper")]))))
            .CreateClient();

        var user = await client.GetFromJsonAsync<UserDto>("/users/7", Ct);

        Assert.Equal(new UserDto(7, "Grace Hopper"), user);
    }

    [Fact]
    public async Task Health_returns_200()
    {
        var response = await _client.GetAsync("/health", Ct);

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
    }
}
