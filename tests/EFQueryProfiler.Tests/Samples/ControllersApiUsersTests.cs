extern alias ControllersApiSample;

using EFQueryProfiler.Tests.Infrastructure;
using Microsoft.AspNetCore.Mvc.Testing;
using ControllersProgram = ControllersApiSample::Program;

namespace EFQueryProfiler.Tests.Samples;

// Both samples declare a global Program class; the alias keeps the two apart.
public sealed class ControllersApiUsersTests(WebApplicationFactory<ControllersProgram> factory, PostgresFixture postgres)
    : UsersApiTests<ControllersProgram>(factory, postgres), IClassFixture<WebApplicationFactory<ControllersProgram>>
{
    protected override string? ExpectedHandler => "UsersController.Get";
}
