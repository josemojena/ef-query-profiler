using Microsoft.AspNetCore.Http.HttpResults;
using MinimalApi.Lab;
using Samples.Shared.Data;
using Samples.Shared.Users;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddHealthChecks();
// The sample's database is the compose container with test data, which may be thrown away: measuring runs the query.
builder.Services.AddQueryProfiler(options => options.MeasurePlans = true);
// For samples/SpaClient run with `npm run dev:direct`, which calls this API from its own origin.
builder.Services.AddCors(cors => cors.AddDefaultPolicy(policy =>
    policy.WithOrigins("http://localhost:5180").WithQueryProfilerHeaders()));
builder.Services.AddSampleDatabase(builder.Configuration.GetConnectionString("App")
    ?? throw new InvalidOperationException("ConnectionStrings:App is not set; see the README."));

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.UseQueryProfiler();
}
await app.Services.MigrateSampleDatabaseAsync();
app.UseCors();

app.MapGet("/users/{id:int}", async Task<Results<Ok<UserDto>, NotFound>> (int id, IUserDirectory users, CancellationToken ct) =>
    await users.FindAsync(id, ct) is { } user
        ? TypedResults.Ok(user)
        : TypedResults.NotFound());

app.MapHealthChecks("/health");
app.MapQueryLab();

app.Run();
