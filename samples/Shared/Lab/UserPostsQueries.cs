using Microsoft.EntityFrameworkCore;
using Samples.Shared.Data;

namespace Samples.Shared.Lab;

public static class UserPostsQueries
{
    public static async Task<List<UserWithPosts>> NPlusOneAsync(AppDbContext db, CancellationToken ct)
    {
        var users = await db.Users.AsNoTracking()
            .OrderBy(u => u.Id)
            .Select(u => new { u.Id, u.Name })
            .ToListAsync(ct);

        var result = new List<UserWithPosts>(users.Count);
        foreach (var user in users)
        {
            var titles = await db.Posts.AsNoTracking()
                .Where(p => p.AuthorId == user.Id)
                .OrderBy(p => p.Id)
                .Select(p => p.Title)
                .ToListAsync(ct);
            result.Add(new UserWithPosts(user.Id, user.Name, titles));
        }
        return result;
    }

    public static Task<List<UserWithPosts>> ProjectionAsync(AppDbContext db, CancellationToken ct) =>
        db.Users.AsNoTracking()
            .OrderBy(u => u.Id)
            .Select(u => new UserWithPosts(u.Id, u.Name, u.Posts.OrderBy(p => p.Id).Select(p => p.Title).ToList()))
            .ToListAsync(ct);

    public static Task<List<UserWithPosts>> IncludeAsync(AppDbContext db, CancellationToken ct) =>
        ToDtos(db.Users.AsNoTracking().Include(u => u.Posts.OrderBy(p => p.Id)), ct);

    public static Task<List<UserWithPosts>> SplitQueryAsync(AppDbContext db, CancellationToken ct) =>
        ToDtos(db.Users.AsNoTracking().Include(u => u.Posts.OrderBy(p => p.Id)).AsSplitQuery(), ct);

    private static async Task<List<UserWithPosts>> ToDtos(IQueryable<User> users, CancellationToken ct) =>
        [.. (await users.OrderBy(u => u.Id).ToListAsync(ct))
            .Select(u => new UserWithPosts(u.Id, u.Name, [.. u.Posts.Select(p => p.Title)]))];

    public static async Task<List<UserWithPosts>> ContainsAsync(AppDbContext db, CancellationToken ct)
    {
        var users = await db.Users.AsNoTracking()
            .OrderBy(u => u.Id)
            .Select(u => new { u.Id, u.Name })
            .ToListAsync(ct);

        var authorIds = users.Select(u => u.Id).ToList();
        var posts = await db.Posts.AsNoTracking()
            .Where(p => authorIds.Contains(p.AuthorId))
            .OrderBy(p => p.Id)
            .Select(p => new { p.AuthorId, p.Title })
            .ToListAsync(ct);
        var postsByAuthor = posts.ToLookup(p => p.AuthorId);

        return [.. users.Select(u => new UserWithPosts(u.Id, u.Name, [.. postsByAuthor[u.Id].Select(p => p.Title)]))];
    }
}
