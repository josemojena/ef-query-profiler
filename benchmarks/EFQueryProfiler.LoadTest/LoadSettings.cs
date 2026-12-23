namespace EFQueryProfiler.LoadTest;

public enum LoadMode
{
    /// <summary>No profiler.</summary>
    Off,

    /// <summary>Every request recorded and analyzed, without the line of code that ran each query.</summary>
    Basic,

    /// <summary>Everything on: the line of code, and a panel open on the live stream.</summary>
    Full,
}

public sealed record LoadSettings(LoadMode? Mode, int Requests, int Warmup, int Concurrency, int Rounds, string ConnectionString, string? Output, bool MemoryOnly)
{
    // The compose database (compose.yml), in a database of its own.
    private const string ComposeDatabase =
        "Host=127.0.0.1;Port=5472;Database=ef_query_profiler_load;Username=profiler;Password=profiler";

    public static LoadSettings Parse(string[] args)
    {
        string? Value(string name) => Array.IndexOf(args, name) is var i and >= 0 && i + 1 < args.Length ? args[i + 1] : null;

        return new LoadSettings(
            Value("--mode") is { } mode ? Enum.Parse<LoadMode>(mode, ignoreCase: true) : null,
            int.Parse(Value("--requests") ?? "10000"),
            int.Parse(Value("--warmup") ?? "1000"),
            int.Parse(Value("--concurrency") ?? "16"),
            int.Parse(Value("--rounds") ?? "3"),
            Value("--db") ?? Environment.GetEnvironmentVariable("EF_QUERY_PROFILER_LOAD_DB") ?? ComposeDatabase,
            Value("--out"),
            args.Contains("--memory-only"));
    }

    public IEnumerable<string> ChildArgs(LoadMode mode) =>
        ["--mode", mode.ToString(), "--requests", Requests.ToString(), "--warmup", Warmup.ToString(),
         "--concurrency", Concurrency.ToString(), "--db", ConnectionString];
}
