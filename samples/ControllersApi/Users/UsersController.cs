using Microsoft.AspNetCore.Mvc;
using Samples.Shared.Users;

namespace ControllersApi.Users;

[ApiController]
[Route("users")]
public sealed class UsersController(IUserDirectory users) : ControllerBase
{
    [HttpGet("{id:int}")]
    public ActionResult<UserDto> Get(int id) =>
        users.Find(id) is { } user ? user : NotFound();
}
