namespace Samples.Shared.Users;

public interface IUserDirectory
{
    Task<UserDto?> FindAsync(int id, CancellationToken ct);
}
