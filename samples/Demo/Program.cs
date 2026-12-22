using System.Text;
using Demo;
using Microsoft.EntityFrameworkCore;

var builder = WebApplication.CreateBuilder(args);

// The data is made up and the database can be thrown away: values may be shown and reads run again.
builder.Services.AddDbContext<DemoDb>(db => db
    .UseNpgsql(builder.Configuration.GetConnectionString("Demo"))
    .EnableSensitiveDataLogging());
builder.Services.AddQueryProfiler(options => options.MeasurePlans = true);

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.UseQueryProfiler();
}

await using (var scope = app.Services.CreateAsyncScope())
{
    await scope.ServiceProvider.GetRequiredService<DemoDb>().CreateAsync();
}

foreach (var scenario in Scenarios.All)
{
    app.MapGet(scenario.Path, (DemoDb db, CancellationToken ct) => scenario.Run(db, ct));
}
app.MapGet("/", () => Results.Content(Page(app.Environment.IsDevelopment()), "text/html", Encoding.UTF8));

app.Run();

static string Page(bool profiled)
{
    var rows = string.Concat(Scenarios.All.Select(s => $"""
        <li><button data-path="{s.Path}">Run</button> <strong>{s.Title}</strong> <code>{(s.Finds == "" ? "no findings" : s.Finds)}</code><br>{s.Look}</li>
        """));
    return $$"""
        <!doctype html>
        <html lang="en">
        <head>
          <meta charset="utf-8">
          <meta name="viewport" content="width=device-width">
          <title>EF Query Profiler demo</title>
          {{(profiled ? "<script src=\"/_profiler/toolbar.js\"></script>" : "")}}
          <style>
            body { font: 16px/1.5 system-ui, sans-serif; max-width: 46rem; margin: 3rem auto; padding: 0 1rem 6rem }
            li { margin: 0 0 1rem } button { font: inherit } ol { padding-left: 1.5rem }
          </style>
        </head>
        <body>
          <h1>EF Query Profiler demo</h1>
          <p>2,000 users, 100,000 posts and 40,000 comments, all made up. Run a query, then open it
             from the bar below or in <a href="/_profiler" target="_blank">the panel</a>.</p>
          <ol>{{rows}}</ol>
          <script>
            for (const button of document.querySelectorAll("button"))
              button.onclick = async () => {
                button.disabled = true;
                await fetch(button.dataset.path).finally(() => { button.disabled = false; });
              };
          </script>
        </body>
        </html>
        """;
}
