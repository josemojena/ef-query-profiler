using Microsoft.EntityFrameworkCore;

namespace Demo;

public sealed class DemoDb(DbContextOptions<DemoDb> options) : DbContext(options)
{
    public DbSet<User> Users => Set<User>();
    public DbSet<Post> Posts => Set<Post>();
    public DbSet<Comment> Comments => Set<Comment>();

    // No index beyond the keys and the foreign keys', which EF Core adds: the demo is about finding the missing ones.
    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<User>().Property(u => u.Name).HasMaxLength(100);
        model.Entity<User>().Property(u => u.Email).HasMaxLength(200);
        model.Entity<Post>().Property(p => p.Title).HasMaxLength(200);
        model.Entity<Post>().Property(p => p.Slug).HasMaxLength(200);
        model.Entity<Comment>().Property(c => c.Body).HasMaxLength(200);
    }

    /// <summary>2,000 users, 100,000 posts and 40,000 comments, all made up and the same every time.</summary>
    public async Task CreateAsync(CancellationToken ct = default)
    {
        await Database.EnsureCreatedAsync(ct);
        if (await Users.AnyAsync(ct))
            return;

        await Database.ExecuteSqlRawAsync("""
            INSERT INTO "Users" ("Name", "Email")
            SELECT 'User ' || n, 'user' || n || '@example.com' FROM generate_series(1, 2000) AS n;

            INSERT INTO "Posts" ("Title", "Slug", "AuthorId", "Views", "PublishedAt")
            SELECT 'Post number ' || n, 'post-' || n, 1 + n % 2000, n * 7919 % 10000,
                   timestamptz '2026-01-01 00:00Z' + n * 7919 % 100000 * interval '5 minutes'
            FROM generate_series(1, 100000) AS n;

            INSERT INTO "Comments" ("Body", "UserId")
            SELECT 'Comment number ' || n, 1 + n % 2000 FROM generate_series(1, 40000) AS n;

            ANALYZE "Users", "Posts", "Comments";
            """, ct);
    }
}

public sealed class User
{
    public int Id { get; set; }
    public required string Name { get; set; }
    public required string Email { get; set; }
    public List<Post> Posts { get; } = [];
    public List<Comment> Comments { get; } = [];
}

public sealed class Post
{
    public int Id { get; set; }
    public required string Title { get; set; }
    public required string Slug { get; set; }
    public int AuthorId { get; set; }
    public User Author { get; set; } = null!;
    public int Views { get; set; }
    public DateTimeOffset PublishedAt { get; set; }
}

public sealed class Comment
{
    public int Id { get; set; }
    public required string Body { get; set; }
    public int UserId { get; set; }
}
