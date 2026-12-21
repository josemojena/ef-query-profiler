using Samples.Shared.Data;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllersWithViews();
builder.Services.AddHealthChecks();
builder.Services.AddQueryProfiler();
builder.Services.AddSampleDatabase(builder.Configuration.GetConnectionString("App")
    ?? throw new InvalidOperationException("ConnectionStrings:App is not set; see the README."));

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.UseQueryProfiler();
}
await app.Services.MigrateSampleDatabaseAsync();

app.MapControllers();
app.MapHealthChecks("/health");

app.Run();
