extern alias ControllersApiSample;

using Microsoft.AspNetCore.Mvc.Testing;
using ControllersProgram = ControllersApiSample::Program;

namespace EFQueryProfiler.Tests.Samples;

// Both samples declare a global Program class; the alias keeps the two apart.
public sealed class ControllersApiUsersTests(WebApplicationFactory<ControllersProgram> factory)
    : UsersApiTests<ControllersProgram>(factory), IClassFixture<WebApplicationFactory<ControllersProgram>>;
