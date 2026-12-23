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

![The bar at the foot of a page flags an N+1; its queries show the line of code behind each; the profiler page gives the LINQ that replaces the loop, finds the index a slow query misses and measures the query with it.](https://raw.githubusercontent.com/josemojena/ef-query-profiler/main/docs/media/first-look.gif)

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

It needs the `WebApplication` that `WebApplication.CreateBuilder(args).Build()` returns. An app that
still uses a `Startup` class is not supported, and stops at startup with a message that says so.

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

**Any other HTML,** such as Blazor's `App.razor` or a page a Minimal API writes. Load the bar's
script in Development:

```html
<script src="/_profiler/toolbar.js"></script>
```

**A SPA on another dev server.** Load `/_profiler/toolbar.js` from the API in development, for
example through your dev server's proxy. A Vite plugin that does it for you is in the
[repository](https://github.com/josemojena/ef-query-profiler/tree/main/vite-plugin), not on npm yet.
If the page calls the API across origins, let CORS carry the profiler's headers, and call
`UseQueryProfiler()` before `UseCors()`:

```csharp
builder.Services.AddCors(cors => cors.AddDefaultPolicy(policy =>
    policy.WithOrigins("http://localhost:5173").WithQueryProfilerHeaders()));
```

## Work outside requests

What your app does outside a request is profiled too:

- **Startup.** Everything before the app listens, such as migrations and seeding, is one profile.
- **Between requests.** Queries outside any request, such as a hosted service's, go to
  background profiles, each closed once 200 ms pass with none. Only the last 20 are kept, so a
  job that runs every second does not push your requests out.
- **Tasks.** A job you want to read on its own gets a profile of its own, as a request does. It
  runs in a service scope of its own:

```csharp
public sealed class DigestWorker(IServiceProvider services) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            await services.ProfileTaskAsync("send-digest", async (scope, ct) =>
            {
                var db = scope.GetRequiredService<AppDbContext>();
                // ...
            }, stoppingToken);
            await Task.Delay(TimeSpan.FromMinutes(1), stoppingToken);
        }
    }
}
```

**A console app** uses the generic host and calls `UseQueryProfiler()` on it. If it never runs
the host, its whole run is one profile, printed in the terminal as it ends:

```csharp
var builder = Host.CreateApplicationBuilder(args);
builder.Services.AddQueryProfiler();

using var host = builder.Build();
host.UseQueryProfiler();
```

```text
[ef-query-profiler] script ConsoleReport · 13 queries · 35.62 ms in db · 8 operations · 1 warning · 325.27 ms · 195dc5
  N+1        Posts.ToListAsync, 6 times  samples/Shared/Lab/UserPostsQueries.cs:18  → projection: 1 query instead of 7
```

It records only in Development: set `DOTNET_ENVIRONMENT=Development`, as the worker template's
`launchSettings.json` does. Outside Development, `ProfileTaskAsync()` only runs the task in its
scope.

**In your API's panel.** A worker or a console app can send its profiles to the panel of an app
running on the same machine. Give both the same key, of 16 characters or more, and tell the sender
where the panel is:

| Setting                          | In the app with the panel | In the worker or console app       |
| -------------------------------- | ------------------------- | ---------------------------------- |
| `EF_QUERY_PROFILER_RECEIVER_KEY` | the key                   | the same key                       |
| `EF_QUERY_PROFILER_SEND_TO`      | —                         | `http://localhost:5080/_profiler`  |

They are also the options `ReceiverKey` and `SendTo`. Without a key, the panel takes no profiles.
A console app's run says where it went:

```text
[ef-query-profiler] script ConsoleReport · 13 queries · 30.51 ms in db · 8 operations · 1 warning · 272.35 ms · c1b2a8
  N+1        Posts.ToListAsync, 6 times  samples/Shared/Lab/UserPostsQueries.cs:18  → projection: 1 query instead of 7
  http://localhost:5080/_profiler/c1b2a8
```

A script or a task that runs long shows in the panel as it grows, once a second. Explain plan
works only in the panel of the process that ran the query.

Once there is more than requests, the panel's list splits them: **Requests**, **Tasks** (tasks
and console runs) and **Between requests** (startup and background).

## Query limits in your tests

A test can fail when a route asks the database for too much, so an N+1 that someone adds next month
stops there. It uses the same package: nothing else to install, and any test framework.

```csharp
using EFQueryProfiler.Testing;

[Fact]
public async Task The_user_list_asks_once()
{
    using var response = await factory.CreateClient().GetAsync("/users");

    var queries = await factory.Services.QueriesOfAsync(response);

    queries.ShouldRunAtMost(2).ShouldNotRepeat();
}
```

`factory` is a `WebApplicationFactory<Program>`, over a real database with at least two rows of what
the route lists: with one, a loop runs once and cannot be told from a query. A failure says what ran,
from where and how to fix it:

```text
GET /users ran the same statement more than once:

  6 × Posts.ToListAsync  src/Users/UserQueries.cs:18
      SELECT p."Title" FROM "Posts" AS p WHERE p."AuthorId" = @user_Id ORDER BY p."Id"
      → projection: 1 query instead of 7
```

- `ShouldRunAtMost(limit)` counts every query of the request, as the panel does.
- `ShouldNotRepeat()` fails when a statement runs twice, with other values or the same ones. It does
  not wait for `NPlusOneThreshold`, because tests have few rows. `ShouldNotRepeat(moreThan: 2)` allows
  a pair. The statements of one `SaveChanges` count as one.
- `Count` and `Queries` are there for assertions of your own.

The queries are those of that response's request, so tests can run in parallel. The app must run in
Development, as `WebApplicationFactory` does by default. If the profiler did not record the request,
`QueriesOfAsync` throws: a test never passes because nothing was watching.

There is no check on time: it depends on the machine, and a test that fails now and then gets ignored.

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
| `ReceiverKey`       | none         | Lets a worker or console app of this machine send its profiles to this panel with this key |
| `SendTo`            | none         | Sends this process's profiles to that panel, as in `http://localhost:5080/_profiler` |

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
- A panel with `ReceiverKey` takes profiles from processes of the same machine that send its key,
  never from a page: one with an `Origin` header is refused, as is one over 16 MB, of another
  schema or with a wrong key. The key only proves the sender knows it: use a key of your own, not
  a password. Sending never holds up the work: a queue that drops its oldest profiles when full,
  three tries, and two seconds at most when the process ends.

## Requirements

- .NET 10 and EF Core 10 with a relational provider.
- Built for PostgreSQL through Npgsql, and tested with SQLite too. The profiler reads EF Core's
  diagnostic events and does not depend on any provider, so the table below says what you get
  with each.
- Finding your line of code needs your app's symbols (the `.pdb` files a Debug build writes). If
  a query has no line, tag it with `TagWithCallSite()`.

What the test suite has run against:

| Component                            | Versions                 |
| ------------------------------------ | ------------------------ |
| .NET and ASP.NET Core                | 10.0.12                  |
| EF Core                              | 10.0.16; installs on 10.0.0 |
| Npgsql.EntityFrameworkCore.PostgreSQL | 10.0.4                  |
| PostgreSQL                           | 14.25, 16.16, 17.12 and 18.6 |

Plans for queries whose values are hidden need PostgreSQL 12 or newer. On 12 and 13, trying an
index cannot tell a table never counted from an empty one; the rest works.

What works with each provider:

| Feature                                          | PostgreSQL | SQLite | Other relational providers |
| ------------------------------------------------ | ---------- | ------ | -------------------------- |
| Queries, timings, your line of code, writes      | Yes        | Yes    | Expected, not tested       |
| N+1 and duplicate warnings, with the LINQ fix    | Yes        | Yes    | Expected, not tested       |
| Rows a query read                                | Yes        | No     | No                         |
| SQL hints that apply to any engine               | Yes        | Yes    | Expected, not tested       |
| PostgreSQL's own hints (`ILIKE`, `NOT IN`, …)    | Yes        | No     | No                         |
| Plans, index advice, trials and session analysis | Yes        | No     | No                         |

Rows need the reader to say whether your code read to the end, and only Npgsql's does: without it,
`FirstOrDefault()` reading one row of a thousand would look like a query that returned one.

## Troubleshooting

**`/_profiler` answers 404.** One of these:

- The app does not run in Development: check `ASPNETCORE_ENVIRONMENT`. A published app runs in
  Production unless you say otherwise.
- `EF_QUERY_PROFILER_DISABLED=1` is set.
- You did not open it as `localhost`, `127.0.0.1` or `[::1]`, or the app is in a container, or
  behind a proxy that adds `X-Forwarded-For`. The panel answers only its own machine.

**"Unable to find the query profiler services".** `UseQueryProfiler()` runs without
`builder.Services.AddQueryProfiler()`.

**A request shows no queries.** The profiler sees only what goes through EF Core. Dapper or a
`DbCommand` of your own does not, even on EF Core's connection.

**A query has no line of code.** Its symbols are missing, or its file is outside the repository
the app runs from, as with a library of yours that comes as a package. `TagWithCallSite()` gives it
one. If no query has a line, check that `CaptureOrigin` is on.

**The rows are missing.** Either your code stopped reading before the end, or the provider is not
Npgsql. If it is only in the first requests, call `UseQueryProfiler()` earlier: see
[Install](#install).

**Values show as hidden, or Measure it is missing.** Values need `EnableSensitiveDataLogging()` on
your `DbContext`. Measuring needs that and `MeasurePlans`.

**Explain plan does not offer itself, or refuses.** It needs PostgreSQL, 12 or newer when values
are hidden, and the panel of the process that ran the query.

**A SPA's calls do not join its page in the bar.** They cross origins: add
`WithQueryProfilerHeaders()` to the CORS policy, and call `UseQueryProfiler()` before `UseCors()`.

**A worker's profiles do not arrive.** Its log says why, once. Usually the keys differ, or
`EF_QUERY_PROFILER_SEND_TO` lacks the `/_profiler` at the end.

## Limitations

- **One process, one history.** Profiles live in the memory of the process that recorded them.
  With several instances of your API, each has its own panel and sees only its own requests; a
  worker joins one of them only on the same machine, with `SendTo`.
- **Blazor Server, SignalR and other WebSockets.** A circuit or a hub lives on one connection for
  as long as the page is open, so it is not profiled as a request: the queries of each interaction
  are a background profile, named by the line of your component that ran the first one.
- **Responses that stream for long**, such as your own server-sent events, are one request: their
  queries join its profile until it ends, up to 1,000 queries.
- **Development only.** Nothing is recorded in any other environment, and the panel is not
  mapped there.

## License

MIT. A port of [query-profiler](https://github.com/josemojena/query-profiler), the profiler for
Node by the same author, also MIT.
