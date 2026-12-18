using Microsoft.AspNetCore.Mvc.Testing;

namespace EFQueryProfiler.Tests.Samples;

public sealed class MinimalApiUsersTests(WebApplicationFactory<Program> factory)
    : UsersApiTests<Program>(factory), IClassFixture<WebApplicationFactory<Program>>;
