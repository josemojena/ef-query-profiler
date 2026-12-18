using Samples.Shared.Users;

namespace EFQueryProfiler.Tests.Infrastructure;

public sealed class InMemoryUserDirectory(IReadOnlyList<UserDto> users) : IUserDirectory
{
    public Task<UserDto?> FindAsync(int id, CancellationToken ct) =>
        Task.FromResult(users.FirstOrDefault(u => u.Id == id));
}
