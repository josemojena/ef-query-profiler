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

dotnet build
dotnet test

dotnet run --project samples/MinimalApi --no-launch-profile --urls http://localhost:5080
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
