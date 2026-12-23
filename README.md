# EF Query Profiler

A development-time database profiler for EF Core: for every request your app serves, what EF Core
did in the database and why. A .NET port of [query-profiler](https://query-profiler.dev).

> In beta. To use it in your app, read the [package's README](src/EFQueryProfiler/README.md). This
> page is for working on the profiler itself.

## Requirements

| What       | Version                          |
| ---------- | -------------------------------- |
| .NET SDK   | 10.0.401 or later 10.0.x (`global.json`) |
| Docker     | Any recent version, for PostgreSQL and Testcontainers |

## Development

```bash
# PostgreSQL for the samples, on 127.0.0.1:5472
docker compose up -d --wait

# Connection string for the Minimal API sample, kept out of the repository
dotnet user-secrets set "ConnectionStrings:App" \
  "Host=localhost;Port=5472;Database=ef_query_profiler;Username=profiler;Password=profiler" \
  --project samples/MinimalApi

dotnet tool restore
dotnet build
dotnet test

dotnet run --project samples/MinimalApi       # http://localhost:5080
dotnet run --project samples/ControllersApi   # http://localhost:5081
```

To see what the profiler finds, without setting anything up beyond PostgreSQL:

```bash
dotnet run --project samples/Demo             # http://localhost:5082
```

It fills a database of its own with 100,000 made-up posts, and its page has a button for each kind
of finding: a loop, a missing index, a deep page and so on.

MinimalApi and ControllersApi apply the migrations and seed six users with two posts each when they start. The
tests need only Docker: they start their own PostgreSQL with Testcontainers.

The profiler's panel is at `/_profiler` on either sample. ControllersApi's page at `/` shows the bar
on HTML that .NET serves. For a SPA that Vite serves, start MinimalApi and then:

```bash
cd samples/SpaClient && npm install
npm run dev          # http://localhost:5180, calling the API through Vite's proxy
npm run dev:direct   # the same, calling http://localhost:5080 across origins
```

The panel's source is in `ui/`; `npm run build` there updates the scripts embedded in the library.

The library's public API is listed in `src/EFQueryProfiler/PublicAPI.Unshipped.txt`. A change to it
fails the build until that file says the same, so every API change shows up in the diff.

A new migration, after changing the model in `samples/Shared/Data`:

```bash
dotnet ef migrations add <Name> --project samples/Shared --startup-project samples/MinimalApi --output-dir Data/Migrations
```

Stop PostgreSQL with `docker compose down`; add `-v` to drop its data as well.

What CI runs (`.github/workflows/ci.yml`), each step also runnable here:

| Step                         | Locally                                                         |
| ---------------------------- | --------------------------------------------------------------- |
| Panel and Vite plugin        | `npm ci && npm run check && npm test` in `ui` and `vite-plugin` |
| .NET tests, PostgreSQL 14–18 | `EF_QUERY_PROFILER_TEST_POSTGRES=postgres:16-alpine dotnet test --project tests/EFQueryProfiler.Tests` |
| Panel in a browser           | MinimalApi and Demo running, then `npm ci && npx playwright install chromium && npm test` in `tests/Browser` |
| Pack and install from scratch | `build/clean-install.sh`                                       |
| Load test, against a budget  | `dotnet run --project benchmarks/EFQueryProfiler.LoadTest -c Release` |
| Capture benchmarks           | `dotnet run --project benchmarks/EFQueryProfiler.Benchmarks -c Release -- --filter '*'` |

The figures, and the budget the load test enforces, are in [docs/performance.md](docs/performance.md).

## Layout

| Path                          | What it is                                   |
| ----------------------------- | -------------------------------------------- |
| `src/EFQueryProfiler`         | The library, the future NuGet package; its `README.md` is the package's |
| `samples/Demo`                | One query for each kind of finding, over synthetic data |
| `samples/MinimalApi`          | A Minimal API that uses it                   |
| `samples/ControllersApi`      | The same API with controllers, and a page    |
| `samples/SpaClient`           | A React SPA, served by Vite, that calls it   |
| `samples/Shared`              | Model and services shared by both APIs       |
| `ui`                          | The panel and the bar, in TypeScript         |
| `vite-plugin`                 | Optional Vite plugin that adds the bar while developing |
| `tests/EFQueryProfiler.Tests` | xUnit v3 tests, on Microsoft.Testing.Platform |
| `tests/Browser`               | The panel in Chromium, with Playwright       |
| `benchmarks`                  | BenchmarkDotNet for capture; an HTTP load test |
| `build/clean-install.sh`      | Packs the library and installs it in a new app |

To contribute, read [CONTRIBUTING.md](CONTRIBUTING.md). To report a vulnerability, read
[SECURITY.md](SECURITY.md). What changed is in [CHANGELOG.md](CHANGELOG.md).

## License

MIT. A port of [query-profiler](https://github.com/josemojena/query-profiler), by the same author
and also MIT.
