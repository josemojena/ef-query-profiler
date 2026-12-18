using Microsoft.EntityFrameworkCore;
using Samples.Shared.Data;

namespace Samples.Shared.Users;

public sealed class EfUserDirectory(AppDbContext db) : IUserDirectory
{
    public Task<UserDto?> FindAsync(int id, CancellationToken ct) => db.Users
        .Where(u => u.Id == id)
        .Select(u => new UserDto(u.Id, u.Name))
        .SingleOrDefaultAsync(ct);
}
