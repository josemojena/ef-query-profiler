using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Samples.Shared.Data;
using Samples.Shared.Lab;

var builder = Host.CreateApplicationBuilder(args);
builder.Logging.AddFilter("Microsoft", LogLevel.Warning);
builder.Services.AddQueryProfiler();
builder.Services.AddSampleDatabase(builder.Configuration.GetConnectionString("App")
    ?? throw new InvalidOperationException("ConnectionStrings:App is not set; see the README."));

using var host = builder.Build();
host.UseQueryProfiler();

await host.Services.MigrateSampleDatabaseAsync();
await using (var scope = host.Services.CreateAsyncScope())
{
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    foreach (var user in await UserPostsQueries.NPlusOneAsync(db, CancellationToken.None))
        Console.WriteLine($"{user.Name}: {user.Posts.Count} posts");
}
