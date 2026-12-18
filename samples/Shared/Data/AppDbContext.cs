using Microsoft.EntityFrameworkCore;

namespace Samples.Shared.Data;

public sealed class AppDbContext(DbContextOptions<AppDbContext> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Post> Posts => Set<Post>();

    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<User>().Property(u => u.Name).HasMaxLength(100);
        model.Entity<Post>().Property(p => p.Title).HasMaxLength(200);
    }
}
