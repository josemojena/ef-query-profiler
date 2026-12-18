using Samples.Shared.Users;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddHealthChecks();
builder.Services.AddSingleton<IUserDirectory>(
    new InMemoryUserDirectory([new(1, "Ada Lovelace"), new(2, "Alan Turing")]));

var app = builder.Build();

app.MapControllers();
app.MapHealthChecks("/health");

app.Run();
