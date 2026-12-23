# Performance

What the profiler costs an app in Development, measured two ways, and the budget the load test holds it to.

The baseline below was measured on an Apple M4 Pro (14 cores), .NET 10.0.12, EF Core 10.0.16,
Npgsql 10.0.4 and PostgreSQL 18 in Docker, in Release.

## The whole stack: 10,000 HTTP requests

`benchmarks/EFQueryProfiler.LoadTest` starts an API on Kestrel in Development with the samples'
`AppDbContext` and data, and sends it 10,000 requests, 16 at a time, after 1,000 to warm up. Half
read one user, half read a page of posts: one query each. It does this in three modes:

| Mode  | What is on                                                                     |
| ----- | ------------------------------------------------------------------------------ |
| Off   | No profiler.                                                                   |
| Basic | Every request recorded and analyzed, without the line of code (`CaptureOrigin = false`). |
| Full  | The defaults, with the line of code, and a panel tab reading the live stream.  |

Each mode runs in a process of its own, and modes take turns for three rounds; each figure is the
median of its rounds.

```sh
docker compose up -d
dotnet run --project benchmarks/EFQueryProfiler.LoadTest -c Release
```

`--requests`, `--warmup`, `--concurrency`, `--rounds`, `--db` and `--out report.md` change the run.

Baseline:

| Mode  | p50 ms | p95 ms | p99 ms | Requests/s | Allocated KB/request | Heap MB | Working set MB |
| ----- | -----: | -----: | -----: | ---------: | -------------------: | ------: | -------------: |
| Off   |   1.26 |   2.12 |   3.74 |      11648 |                 83.7 |     8.8 |            303 |
| Basic |   1.35 |   2.18 |   3.78 |      10932 |                103.2 |     9.2 |            309 |
| Full  |   1.55 |   2.55 |   4.61 |       9392 |                181.9 |    10.3 |            318 |

Allocations count the whole process, the client sending the requests too. The client is the same
in every mode, so the differences are the profiler's: about 20 KB a request in Basic, 98 KB in
Full. Heap is the managed heap after a full collection, with the history the run left: it stays
flat because the history is bounded.

Almost all of Full's extra cost is the line of code. The profiler takes it from a
`StackTrace` with file information, and .NET resolves the file and line of every frame on the
stack, dozens in an ASP.NET Core request, to keep one. Turn `CaptureOrigin` off if that matters,
and tag the queries you care about with `TagWithCallSite()`.

## Capture alone: BenchmarkDotNet

`benchmarks/EFQueryProfiler.Benchmarks` runs queries against SQLite in memory, through
`ProfileTaskAsync`, the same path as a request. SQLite answers in microseconds, so the profiler's
share is as large here as it will ever be.

```sh
dotnet run --project benchmarks/EFQueryProfiler.Benchmarks -c Release -- --filter '*'
```

| Work              | Mode              |      Mean | Allocated |
| ----------------- | ----------------- | --------: | --------: |
| 1 query           | Off               |  32.01 µs |  68.03 KB |
| 1 query           | Capture           |  39.48 µs |  82.38 KB |
| 1 query           | CaptureWithOrigin |  53.51 µs | 113.45 KB |
| 7 queries, an N+1 | Off               | 113.79 µs | 144.20 KB |
| 7 queries, an N+1 | Capture           | 158.00 µs | 229.07 KB |
| 7 queries, an N+1 | CaptureWithOrigin | 281.85 µs | 437.24 KB |

Recording costs about 7 µs and 13 KB a query, the analysis and the history included. The line
of code adds about 18 µs and 30 KB a query here, with a short stack; more in a request.

## The budget

`benchmarks/EFQueryProfiler.LoadTest/budget.json` says how much each mode may add over Off. The
load test exits with 1 when a mode goes over:

| Mode  | p50 ms | p95 ms | Allocated KB/request | Heap MB |
| ----- | -----: | -----: | -------------------: | ------: |
| Basic |    0.5 |    1.5 |                   25 |       5 |
| Full  |    1.0 |    3.0 |                  120 |       5 |

The allocations are the tight part: they barely change from run to run or machine to machine,
and sit about 25% over the baseline. Times change with the machine: on a CI runner, the app, its
clients and the database share two cores. CI therefore runs with `--memory-only`, which reports the
times and enforces only the memory. Run it without that option on your machine to check the times.
Lower a budget when a change makes the profiler cheaper.
