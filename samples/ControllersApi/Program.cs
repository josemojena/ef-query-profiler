using Samples.Shared.Data;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddHealthChecks();
builder.Services.AddSampleDatabase(builder.Configuration.GetConnectionString("App")
    ?? throw new InvalidOperationException("ConnectionStrings:App is not set; see the README."));

var app = builder.Build();
await app.Services.MigrateSampleDatabaseAsync();

app.MapControllers();
app.MapHealthChecks("/health");

app.Run();
