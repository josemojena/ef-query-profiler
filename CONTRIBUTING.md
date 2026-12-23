# Contributing

The [README](README.md) says how to start the database, run the samples and run each step of CI.
`samples/Demo` is the quickest way to see a change: every kind of finding is one button away.

## Before you open a pull request

- `dotnet build` with no warnings, and `dotnet test`. The tests need Docker.
- For a change in `ui/`, `npm run check`, `npm test` and `npm run build`, and commit the scripts it
  writes in `src/EFQueryProfiler/Ui`: they ship in the package, and CI compares them.
- For a change a user can notice, a line in [CHANGELOG.md](CHANGELOG.md).

## What to know about the code

- **The library depends on EF Core's relational package and nothing else.** It reads EF Core's
  diagnostic events. What it needs from Npgsql it looks up by name, so do not reference it.
- **It must never break the app it watches.** A failure while recording loses a query from the
  profile, not the request.
- **Nothing sensitive by default.** A new field that can hold a value of the user's data follows
  `EnableSensitiveDataLogging()`, with a test for both cases.
- **Comments say why,** when the code cannot. They do not repeat what it does.

## A new rule

1. Add it to `HintRules.cs` if the SQL and the model are enough, or to `PlanRules.cs` if it needs
   the plan.
2. Say which engine it applies to: `"*"` only if it is true of any database.
3. Write a test where it speaks and one where it stays quiet. A rule that cries wolf is worse than
   none.
4. Add its row to [docs/rules.md](docs/rules.md) and, if it helps to see it, a scenario to
   `samples/Demo`.

## The public API

Everything is `internal` unless a user needs it. `PublicAPI.Unshipped.txt` lists the rest, and the
build fails until it matches the code, so every change to it shows in the diff.

## Performance

[docs/performance.md](docs/performance.md) has the figures. The load test fails when a mode costs
more than `budget.json` allows. CI enforces only the memory, so run it on your machine when a change
may cost time. Raise a budget only with a reason in the pull request.

## Releasing

1. Move the lines of `PublicAPI.Unshipped.txt` to `PublicAPI.Shipped.txt`.
2. Date the version in `CHANGELOG.md`, and set `<Version>` in `EFQueryProfiler.csproj`.
3. Push to `main` and wait for CI.
4. Push a tag with the version, such as `v0.1.0-beta.1`. `release.yml` runs CI on it and, once the
   `nuget` environment is approved, publishes the package that CI packed. There is no API key to
   keep: nuget.org trusts that workflow.
5. Once it is on nuget.org, set `PackageValidationBaselineVersion` to it: packing fails on a change
   that breaks the users of that version. To break them on purpose, say so in the changelog, pack
   once with `-p:ApiCompatGenerateSuppressionFile=true` and commit the file it writes.
