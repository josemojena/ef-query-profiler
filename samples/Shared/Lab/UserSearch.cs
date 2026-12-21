using Microsoft.EntityFrameworkCore;
using Samples.Shared.Data;

namespace Samples.Shared.Lab;

public sealed record UserName(int Id, string Name);

public static class UserSearch
{
    // A first version of a search page, as apps often write one: the profiler's hints point at each part.
    public static Task<List<UserName>> PageAsync(AppDbContext db, string text, int page, CancellationToken ct) =>
        db.Users.AsNoTracking()
            .Where(u => u.Name.Contains(text))
            .OrderBy(u => u.Name)
            .Skip(page * 10)
            .Take(10)
            .Select(u => new UserName(u.Id, u.Name))
            .ToListAsync(ct);
}
