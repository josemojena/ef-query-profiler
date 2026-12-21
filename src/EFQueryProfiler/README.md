# EF Query Profiler

A development-time profiler for EF Core. For every request your app serves, it shows the SQL that
EF Core ran, how long each query took, how many rows it read, and the line of your code that ran
it. It finds N+1 loops, repeated queries and slow ones, and suggests the LINQ that fixes each
loop. It reads each statement for hints, such as a `LIKE` no index can use, and on PostgreSQL
shows the plan the database would choose for it, what its tables' indexes and statistics say
about it, and the index that would help, as SQL and as `HasIndex` for your model. Across the
requests it has kept, it ranks the indexes, rules and tables by the time their queries took. It
shows all this in a browser panel at
`/_profiler` and, if you want, as one line per request in the terminal.

> Prerelease. The API can still change before 1.0.

## Install

```bash
dotnet add package EFQueryProfiler --prerelease
```

```csharp
builder.Services.AddQueryProfiler();

var app = builder.Build();

if (app.Environment.IsDevelopment())
{
    app.UseQueryProfiler();
}
```

Call `UseQueryProfiler()` right after `Build()`, before any code that queries the database at
startup, such as migrations or seeding. When nobody listens, EF Core stops announcing some events
for a second, and a pooled `DbContext` keeps that decision into the first requests.

You don't need to change `AddDbContext`. The profiler works with `AddDbContext`,
`AddDbContextPool` and `IDbContextFactory`, in Minimal APIs and in controllers. Run the app and
open `/_profiler`.

## The bar on your own pages

**Razor Pages or MVC.** Put the tag in the layout:

```cshtml
@addTagHelper *, EFQueryProfiler

<head>
    <query-profiler-script />
</head>
```

The tag renders the bar's script only while the profiler records the page. Outside Development,
or when the profiler is switched off, it renders nothing.

**A SPA on another dev server.** Load `/_profiler/toolbar.js` from the API in development, for
example through your dev server's proxy. If the page calls the API across origins, let CORS
carry the profiler's headers, and call `UseQueryProfiler()` before `UseCors()`:

```csharp
builder.Services.AddCors(cors => cors.AddDefaultPolicy(policy =>
    policy.WithOrigins("http://localhost:5173").WithQueryProfilerHeaders()));
```

## Options

```csharp
builder.Services.AddQueryProfiler(options =>
{
    options.SlowQueryMs = 50;
    options.Log = true;
});
```

| Option              | Default      | What it does |
| ------------------- | ------------ | ------------ |
| `BasePath`          | `/_profiler` | Where the panel and its API live |
| `SlowQueryMs`       | `100`        | A query slower than this is flagged as slow |
| `NPlusOneThreshold` | `5`          | How many runs of the same statement in one request count as an N+1 |
| `Log`               | `false`      | One line per request in the terminal; `EF_QUERY_PROFILER_LOG=1` also turns it on |
| `CaptureOrigin`     | `true`       | Finds the line of your code behind each query, about 40 µs a query |
| `MeasurePlans`      | `false`      | Lets the panel run a read again with `EXPLAIN ANALYZE` to measure it; only for a database you can throw away |

The app checks the options when it starts, and an invalid value stops it with a clear message.

To group work that isn't a request, or to give a step its own name:

```csharp
using var _ = QueryProfiler.BeginOperation("Users.Import");
```

## Safety

- The profiler records nothing and maps no routes outside Development, or when the
  `EF_QUERY_PROFILER_DISABLED=1` environment variable is set, even if your code calls
  `UseQueryProfiler()`.
- The panel and its API answer only requests to `localhost`, `127.0.0.1` or `[::1]` that come
  from the same machine. An app in a container still records its requests, but a browser outside
  the container sees no panel: open it from inside, or run the app on the host while you profile.
- Parameter values, text literals and SQL comments are hidden unless EF Core itself would log
  them, which takes `EnableSensitiveDataLogging()`. The profiler never records query strings.
- Profiles are kept only in memory: the last 100 requests, up to 32 MB.
- The database is asked for a plan only when you press Explain plan, and only about a query the
  profile recorded: the panel cannot send SQL of its own. `EXPLAIN` estimates without running the
  query. It runs on a connection of its own, made from your DbContext's, in a read-only
  transaction with a 5-second limit that is rolled back, and no profile records it.
- Measure it runs the query for real: `EXPLAIN ANALYZE` reads its rows and takes their time and
  locks. It is off unless you set `MeasurePlans`, and then it runs only reads without
  `FOR UPDATE` or `FOR SHARE`, with the values your app sent (`EnableSensitiveDataLogging()`), in
  a read-only transaction with a 10-second limit that is rolled back. Read-only means a function
  that writes, such as `nextval()`, fails instead of writing. Turn it on only against a test
  database, such as a container with sample data.
- Try this index creates only an index the analysis suggested, under a temporary name, in a
  transaction that is rolled back: the panel sends the index's name, never SQL. While it lasts,
  up to a minute, the table takes no writes. Building an index writes the table's row count to
  `pg_class`, as VACUUM does, and a rollback keeps it: on a table PostgreSQL had not counted yet,
  that count stays, and the trial says so. With `MeasurePlans` on, each side also runs three
  times, after a run that warms the cache.
- Analyze session only asks for plans, as Explain plan does: it measures nothing and creates
  nothing. It plans each distinct statement once, through its median run, four at a time, up to
  the 50 with the most time; it says how many it left out. Cancel, or closing the panel, stops it.

## Requirements

- .NET 10 and EF Core 10 with a relational provider.
- Tested with PostgreSQL through Npgsql. The profiler reads EF Core's diagnostic events and does
  not depend on Npgsql, but no other provider has been tested yet.
- Finding your line of code needs your app's symbols (the `.pdb` files a Debug build writes). If
  a query has no line, tag it with `TagWithCallSite()`.

## License

MIT
