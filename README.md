# EF Query Profiler

A development-time database profiler for EF Core: for every request your app serves, what EF Core
did in the database and why. A .NET port of [query-profiler](https://query-profiler.dev).

> Work in progress. Nothing is published yet.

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

Both samples apply the migrations and seed six users with two posts each when they start. The
tests need only Docker: they start their own PostgreSQL with Testcontainers.

A new migration, after changing the model in `samples/Shared/Data`:

```bash
dotnet ef migrations add <Name> --project samples/Shared --startup-project samples/MinimalApi --output-dir Data/Migrations
```

Stop PostgreSQL with `docker compose down`; add `-v` to drop its data as well.

## Layout

| Path                          | What it is                                   |
| ----------------------------- | -------------------------------------------- |
| `src/EFQueryProfiler`         | The library, the future NuGet package        |
| `samples/MinimalApi`          | A Minimal API that uses it                   |
| `samples/ControllersApi`      | The same API with controllers                |
| `samples/Shared`              | Model and services shared by both samples    |
| `tests/EFQueryProfiler.Tests` | xUnit v3 tests, on Microsoft.Testing.Platform |
