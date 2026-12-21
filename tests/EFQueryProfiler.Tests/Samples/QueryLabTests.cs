extern alias ControllersApiSample;

using EFQueryProfiler.Storage;
using EFQueryProfiler.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Samples.Shared.Data;
using ControllersProgram = ControllersApiSample::Program;

namespace EFQueryProfiler.Tests.Samples;

public abstract class QueryLabTests<TEntryPoint>(WebApplicationFactory<TEntryPoint> factory, PostgresFixture postgres)
    where TEntryPoint : class
{
    private readonly CommandCounter _commands = new();
    private static CancellationToken Ct => TestContext.Current.CancellationToken;

    protected async Task<(string Json, int Commands)> GetAsync(string route)
    {
        var app = factory.WithDatabase(postgres)
            .WithWebHostBuilder(host => host.ConfigureTestServices(services =>
                services.ConfigureDbContext<AppDbContext>(db => db.AddInterceptors(_commands))));
        var client = app.CreateClient();
        await client.GetAsync("/health", Ct);

        _commands.Reset();
        var json = await client.GetStringAsync(route, Ct);

        var profile = Assert.Single(app.Services.GetRequiredService<ProfileHistory>().Snapshot(), p => p.Request.Route == route);
        Assert.Equal(_commands.Count, profile.Queries.Length);
        return (json, _commands.Count);
    }

    [Fact]
    public async Task The_loop_runs_one_query_per_user_and_the_projection_one_in_total()
    {
        var naive = await GetAsync("/lab/nplus1");
        var fixedQuery = await GetAsync("/lab/fixed");

        Assert.Equal(7, naive.Commands);
        Assert.Equal(1, fixedQuery.Commands);
        Assert.Equal(naive.Json, fixedQuery.Json);
    }
}

public sealed class MinimalApiQueryLabTests(WebApplicationFactory<Program> factory, PostgresFixture postgres)
    : QueryLabTests<Program>(factory, postgres), IClassFixture<WebApplicationFactory<Program>>
{
    [Theory]
    [InlineData("/lab/include", 1)]
    [InlineData("/lab/split", 2)]
    [InlineData("/lab/contains", 2)]
    public async Task Include_split_query_and_contains_return_the_same_users(string route, int expectedCommands)
    {
        var reference = await GetAsync("/lab/fixed");
        var other = await GetAsync(route);

        Assert.Equal(expectedCommands, other.Commands);
        Assert.Equal(reference.Json, other.Json);
    }
}

public sealed class ControllersApiQueryLabTests(WebApplicationFactory<ControllersProgram> factory, PostgresFixture postgres)
    : QueryLabTests<ControllersProgram>(factory, postgres), IClassFixture<WebApplicationFactory<ControllersProgram>>;
