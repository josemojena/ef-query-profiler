using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Samples.Shared.Users;

namespace Samples.Shared.Data;

public static class SampleDatabase
{
    private static readonly string[] Authors =
        ["Ada Lovelace", "Alan Turing", "Grace Hopper", "Edsger Dijkstra", "Barbara Liskov", "Donald Knuth"];

    extension(IServiceCollection services)
    {
        public IServiceCollection AddSampleDatabase(string connectionString) => services
            .AddDbContext<AppDbContext>(db => db
                .UseNpgsql(connectionString)
                .UseAsyncSeeding(SeedAsync))
            .AddScoped<IUserDirectory, EfUserDirectory>();
    }

    extension(IServiceProvider services)
    {
        public async Task MigrateSampleDatabaseAsync(CancellationToken ct = default)
        {
            await using var scope = services.CreateAsyncScope();
            await scope.ServiceProvider.GetRequiredService<AppDbContext>().Database.MigrateAsync(ct);
        }
    }

    private static async Task SeedAsync(DbContext db, bool _, CancellationToken ct)
    {
        var users = db.Set<User>();
        if (await users.AnyAsync(ct))
            return;

        foreach (var name in Authors)
        {
            var user = new User { Name = name };
            user.Posts.AddRange([new Post { Title = $"{name}, first post" }, new Post { Title = $"{name}, second post" }]);
            users.Add(user);
        }
        await db.SaveChangesAsync(ct);
    }
}
