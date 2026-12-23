using System.Diagnostics;
using System.Text.Json;
using EFQueryProfiler.LoadTest;

// With --mode, this process is one run. Without it, it starts one process per run, so no mode
// inherits another's JIT, caches or garbage. Modes take turns, round after round, and each figure
// is the median of its rounds: a busy moment on the machine then spoils one round, not one mode.
var settings = LoadSettings.Parse(args);
if (settings.Mode is { } mode)
{
    var result = await LoadRun.RunAsync(mode, settings);
    Console.WriteLine(JsonSerializer.Serialize(result, LoadJson.Default.LoadResult));
    return 0;
}

await LoadRun.PrepareDatabaseAsync(settings.ConnectionString);
var runs = new List<LoadResult>();
for (var round = 1; round <= settings.Rounds; round++)
    foreach (var each in Enum.GetValues<LoadMode>())
    {
        Console.Error.WriteLine($"Round {round}, {each}: {settings.Requests:N0} requests…");
        runs.Add(await RunChildAsync(each, settings));
    }
var results = runs.GroupBy(r => r.Mode).Select(LoadResult.Median).ToList();

var report = LoadReport.Markdown(results, settings);
Console.WriteLine(report);
if (settings.Output is { } output)
    await File.WriteAllTextAsync(output, report);

var broken = Budget.Check(results, Path.Combine(AppContext.BaseDirectory, "budget.json"), settings.MemoryOnly);
foreach (var line in broken)
    Console.Error.WriteLine($"Over budget: {line}");
return broken.Count == 0 ? 0 : 1;

static async Task<LoadResult> RunChildAsync(LoadMode mode, LoadSettings settings)
{
    var start = new ProcessStartInfo(Environment.ProcessPath!) { RedirectStandardOutput = true };
    if (Path.GetFileNameWithoutExtension(Environment.ProcessPath) == "dotnet")
        start.ArgumentList.Add(typeof(LoadRun).Assembly.Location);
    foreach (var arg in settings.ChildArgs(mode))
        start.ArgumentList.Add(arg);

    using var child = Process.Start(start)!;
    var output = await child.StandardOutput.ReadToEndAsync();
    await child.WaitForExitAsync();
    if (child.ExitCode != 0)
        throw new InvalidOperationException($"The {mode} run failed with exit code {child.ExitCode}.");
    return JsonSerializer.Deserialize(output.Trim().Split('\n')[^1], LoadJson.Default.LoadResult)!;
}
