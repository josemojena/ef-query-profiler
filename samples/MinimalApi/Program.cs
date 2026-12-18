using Microsoft.AspNetCore.Http.HttpResults;
using Samples.Shared.Users;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddHealthChecks();
builder.Services.AddSingleton<IUserDirectory>(
    new InMemoryUserDirectory([new(1, "Ada Lovelace"), new(2, "Alan Turing")]));

var app = builder.Build();

app.MapGet("/users/{id:int}", Results<Ok<UserDto>, NotFound> (int id, IUserDirectory users) =>
    users.Find(id) is { } user
        ? TypedResults.Ok(user)
        : TypedResults.NotFound());

app.MapHealthChecks("/health");

app.Run();
