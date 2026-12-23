# Changelog

Changes that a user of the package can notice. Versions follow [semantic versioning](https://semver.org);
until 1.0, a minor version can break the API, and says so here.

## 0.1.0-beta.2 — 2026-12-23

The package's page on NuGet shows the profiler at work. The library is the same as in 0.1.0-beta.1.

## 0.1.0-beta.1 — 2026-12-23

The first version: a port to EF Core of [query-profiler](https://query-profiler.dev), the profiler
for Node.

- **Capture.** Every request's EF Core queries, with their time, their rows, the operation and the
  line of your code behind them. `AddDbContext`, pools and factories need no change.
- **Warnings.** N+1 loops, with the LINQ that replaces them; repeated and slow queries.
- **Hints from the SQL,** on any provider, and more on PostgreSQL. One is EF Core's own: several
  `Include`s of collections that multiply the rows.
- **Explain plan,** on PostgreSQL: the plan, what the indexes and statistics say about it, and the
  missing index as SQL and as `HasIndex`. With `MeasurePlans`, `EXPLAIN ANALYZE` and trials of the
  index too.
- **Analyze session.** The same for every query kept, ranked by the time they took.
- **The panel** at `/_profiler`, live, and **the bar** on your own pages: a tag helper for Razor, a
  script for the rest. A plugin for Vite is in the repository, not on npm yet.
- **Work outside requests.** Startup, hosted services, `ProfileTaskAsync()` and console apps, which
  can send their profiles to your API's panel.
- **Query limits in tests.** `QueriesOfAsync(response)` gives a test the queries of its request, with
  `ShouldRunAtMost()` and `ShouldNotRepeat()`.
- **Safe by default.** Only in Development, only from your machine, with values hidden.

Tested with .NET 10, EF Core 10, PostgreSQL 14 to 18 and SQLite.
