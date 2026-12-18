using Microsoft.AspNetCore.Mvc;
using Samples.Shared.Data;
using Samples.Shared.Lab;

namespace ControllersApi.Lab;

[ApiController]
[Route("lab")]
public sealed class LabController(AppDbContext db) : ControllerBase
{
    [HttpGet("nplus1")]
    public Task<List<UserWithPosts>> NPlusOne(CancellationToken ct) => UserPostsQueries.NPlusOneAsync(db, ct);

    [HttpGet("fixed")]
    public Task<List<UserWithPosts>> Fixed(CancellationToken ct) => UserPostsQueries.ProjectionAsync(db, ct);
}
