using Microsoft.EntityFrameworkCore;
using Samples.Shared.Data;

namespace Samples.Shared.Lab;

/// <summary>Writes the lab shows and then undoes, so the seeded users stay as they are.</summary>
public static class UserWrites
{
    public static async Task<int> RenameEachAsync(AppDbContext db, CancellationToken ct)
    {
        await using var transaction = await db.Database.BeginTransactionAsync(ct);
        var users = await db.Users.OrderBy(u => u.Id).ToListAsync(ct);
        foreach (var user in users)
        {
            user.Name = user.Name.ToUpperInvariant();
            await db.SaveChangesAsync(ct);
        }
        return users.Count;
    }
}
