using Microsoft.AspNetCore.Mvc.Testing;

namespace EFQueryProfiler.Tests.Infrastructure;

public static class SampleApp
{
    extension<TEntryPoint>(WebApplicationFactory<TEntryPoint> factory) where TEntryPoint : class
    {
        public WebApplicationFactory<TEntryPoint> WithDatabase(PostgresFixture postgres) =>
            factory.WithWebHostBuilder(host => host.UseSetting("ConnectionStrings:App", postgres.ConnectionString));
    }
}
