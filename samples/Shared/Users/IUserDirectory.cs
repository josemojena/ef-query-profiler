namespace Samples.Shared.Users;

public interface IUserDirectory
{
    UserDto? Find(int id);
}
