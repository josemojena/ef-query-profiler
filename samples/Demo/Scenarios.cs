using Microsoft.EntityFrameworkCore;

namespace Demo;

/// <param name="Finds">What the profiler says about it: a warning, a hint or a rule of its plan.</param>
public sealed record Scenario(string Path, string Title, string Finds, string Look, Func<DemoDb, CancellationToken, Task<object>> Run);

public static class Scenarios
{
    public static readonly Scenario[] All =
    [
        new("/demo/loop", "A query inside a loop", "n+1",
            "The warning names the line of the loop and writes the query that replaces it.",
            async (db, ct) =>
            {
                var users = await db.Users.AsNoTracking().OrderBy(u => u.Id).Take(20).ToListAsync(ct);
                var result = new List<object>();
                foreach (var user in users)
                {
                    var titles = await db.Posts.Where(p => p.AuthorId == user.Id).OrderBy(p => p.Id).Take(3).Select(p => p.Title).ToListAsync(ct);
                    result.Add(new { user.Name, titles });
                }
                return result;
            }),
        new("/demo/loop-fixed", "The same page in one query", "",
            "One query instead of 21, and no warning.",
            async (db, ct) => await db.Users.OrderBy(u => u.Id).Take(20)
                .Select(u => new { u.Name, Titles = u.Posts.OrderBy(p => p.Id).Take(3).Select(p => p.Title).ToList() })
                .ToListAsync(ct)),
        new("/demo/duplicate", "The same question twice", "duplicate",
            "Two parts of a request each load the same user.",
            async (db, ct) =>
            {
                var header = await db.Users.AsNoTracking().SingleAsync(u => u.Id == 7, ct);
                var body = await db.Users.AsNoTracking().SingleAsync(u => u.Id == 7, ct);
                return new { header = header.Name, body = body.Email };
            }),
        new("/demo/slow", "A slow query", "slow",
            "The database waits 200 ms. Over 100 ms is slow, unless SlowQueryMs says otherwise.",
            async (db, ct) => await db.Database.ExecuteSqlRawAsync("SELECT pg_sleep(0.2)", ct)),
        new("/demo/missing-index", "A filter with no index", "full-scan-missing-index",
            "Explain plan: 100,000 rows read to find one. Try this index measures the fix without keeping it.",
            async (db, ct) => await db.Posts.Where(p => p.Slug == "post-4242").Select(p => p.Title).ToListAsync(ct)),
        new("/demo/latest", "The first few of a sorted table", "sort-without-index",
            "Explain plan: every row sorted to return ten.",
            async (db, ct) => await db.Posts.OrderByDescending(p => p.PublishedAt).ThenBy(p => p.Id).Take(10).Select(p => p.Title).ToListAsync(ct)),
        new("/demo/search", "Text anywhere in a column", "leading-wildcard",
            "Contains() writes LIKE '%…%', which no ordinary index can use.",
            async (db, ct) => await db.Posts.Where(p => p.Title.Contains("4242")).OrderBy(p => p.Id).Take(10).Select(p => p.Title).ToListAsync(ct)),
        new("/demo/lower", "A function around a column", "function-on-column",
            "ToLower() hides the column from its index.",
            async (db, ct) => await db.Users.Where(u => u.Email.ToLower() == "user42@example.com").Select(u => u.Name).ToListAsync(ct)),
        new("/demo/deep-page", "Page 4,500", "deep-offset",
            "Skip(90000) reads and throws away 90,000 rows. The hint writes keyset paging.",
            async (db, ct) => await db.Posts.OrderBy(p => p.Id).Skip(90_000).Take(20).Select(p => p.Title).ToListAsync(ct)),
        new("/demo/everything", "A list without a limit", "many-rows",
            "2,000 users for a page that shows a few.",
            async (db, ct) => (await db.Users.AsNoTracking().OrderBy(u => u.Id).ToListAsync(ct)).Count),
        new("/demo/two-lists", "Two lists in one query", "multiplied-rows",
            "Five users with 50 posts and 20 comments each: 5,000 rows for 350 things.",
            async (db, ct) => (await Lists(db).ToListAsync(ct)).Select(u => new { u.Name, Posts = u.Posts.Count, Comments = u.Comments.Count })),
        new("/demo/two-lists-split", "The same lists with AsSplitQuery", "",
            "Three queries and 355 rows. EF Core buffers these, so the panel cannot count them.",
            async (db, ct) => (await Lists(db).AsSplitQuery().ToListAsync(ct)).Select(u => new { u.Name, Posts = u.Posts.Count, Comments = u.Comments.Count })),
    ];

    private static IQueryable<User> Lists(DemoDb db) =>
        db.Users.AsNoTracking().OrderBy(u => u.Id).Take(5).Include(u => u.Posts).Include(u => u.Comments);
}
