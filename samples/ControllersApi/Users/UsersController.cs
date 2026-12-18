using Microsoft.AspNetCore.Mvc;
using Samples.Shared.Users;

namespace ControllersApi.Users;

[ApiController]
[Route("users")]
public sealed class UsersController(IUserDirectory users) : ControllerBase
{
    [HttpGet("{id:int}")]
    public async Task<ActionResult<UserDto>> Get(int id, CancellationToken ct) =>
        await users.FindAsync(id, ct) is { } user ? user : NotFound();
}
