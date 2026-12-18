namespace Samples.Shared.Users;

public sealed class InMemoryUserDirectory(IReadOnlyList<UserDto> users) : IUserDirectory
{
    public UserDto? Find(int id) => users.FirstOrDefault(u => u.Id == id);
}
