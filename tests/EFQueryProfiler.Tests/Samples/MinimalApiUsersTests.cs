using EFQueryProfiler.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;

namespace EFQueryProfiler.Tests.Samples;

public sealed class MinimalApiUsersTests(WebApplicationFactory<Program> factory, PostgresFixture postgres)
    : UsersApiTests<Program>(factory, postgres), IClassFixture<WebApplicationFactory<Program>>
{
    protected override string? ExpectedHandler => null;
}
