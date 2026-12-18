using Microsoft.Extensions.DependencyInjection;
using Samples.Shared.Data;
using Testcontainers.PostgreSql;

[assembly: AssemblyFixture(typeof(EFQueryProfiler.Tests.Infrastructure.PostgresFixture))]

namespace EFQueryProfiler.Tests.Infrastructure;

public sealed class PostgresFixture : IAsyncLifetime
{
    private readonly PostgreSqlContainer _container = new PostgreSqlBuilder("postgres:18-alpine").Build();

    public string ConnectionString => _container.GetConnectionString();

    // Test classes run in parallel: migrating and seeding here, once, keeps their apps from seeding twice.
    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync();
        await using var services = new ServiceCollection().AddSampleDatabase(ConnectionString).BuildServiceProvider();
        await services.MigrateSampleDatabaseAsync();
    }

    public ValueTask DisposeAsync() => _container.DisposeAsync();
}
