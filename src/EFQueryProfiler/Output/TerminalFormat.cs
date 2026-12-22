using System.Globalization;
using EFQueryProfiler.Analysis;
using EFQueryProfiler.Storage;
using Microsoft.AspNetCore.Http;

namespace EFQueryProfiler.Output;

internal static class TerminalFormat
{
    public const string Prefix = "[ef-query-profiler]";
    private const int ShownWarnings = 5;

    public static string Profile(Profile profile)
    {
        var (request, summary) = (profile.Request, profile.Summary);
        var warnings = profile.Warnings.Length > 0 ? $" · {Count(profile.Warnings.Length, "warning")}" : "";
        var what = profile.Kind is ProfileKind.Document or ProfileKind.Api
            ? $"{request.Method} {request.Url} {profile.Response?.Status.ToString(CultureInfo.InvariantCulture) ?? "-"}"
            : $"{Kind(profile.Kind)} {request.Url}".TrimEnd() + (profile.Outcome == ProfileOutcome.Completed ? "" : $" {Outcome(profile.Outcome)}");
        return $"{Prefix} {what}"
            + $" · {Count(summary.QueryCount, "query", "queries")} · {Ms(summary.DbTimeMs)} ms in db"
            + $" · {Count(summary.OperationCount, "operation")}{warnings} · {Ms(profile.DurationMs)} ms · {profile.Token}";
    }

    private static string Kind(ProfileKind kind) => kind switch
    {
        ProfileKind.Script => "script",
        ProfileKind.Startup => "startup",
        ProfileKind.Task => "task",
        _ => "background",
    };

    private static string Outcome(ProfileOutcome outcome) => outcome switch
    {
        ProfileOutcome.Failed => "failed",
        ProfileOutcome.Cancelled => "cancelled",
        _ => "running",
    };

    public static List<string> Warnings(Profile profile, string? root = null)
    {
        var fixes = profile.Warnings.Any(w => w.Kind == WarningKind.NPlusOne) ? N1Advisor.Fixes(profile, root) : [];
        var rows = profile.Warnings
            .Where(w => w.Kind != WarningKind.Truncated)
            .Select(w => Describe(profile, w, fixes))
            .Distinct()
            .ToList();
        var shown = rows.Take(ShownWarnings).ToList();
        var width = shown.Select(row => row.What.Length).DefaultIfEmpty(0).Max();

        var lines = shown.Select(row => $"{row.Name,-9}  {row.What.PadRight(width)}  {row.Where}{(row.Fix is null ? "" : "  " + row.Fix)}".TrimEnd()).ToList();
        if (rows.Count > ShownWarnings)
            lines.Add($"and {Count(rows.Count - ShownWarnings, "more warning")}");
        if (profile.Summary.UnrecordedQueries is { } unrecorded)
            lines.Add($"{Count(profile.Summary.QueryCount + unrecorded, "query", "queries")}: "
                + $"the first {profile.Summary.QueryCount.ToString("N0", CultureInfo.InvariantCulture)} recorded, the rest only counted");
        return lines;
    }

    private static (string Name, string What, string Where, string? Fix) Describe(Profile profile, Warning warning, Dictionary<string, N1Fix> fixes)
    {
        var query = profile.Queries.FirstOrDefault(q => q.Id == warning.QueryIds.FirstOrDefault());
        var amount = warning.Kind == WarningKind.Slow
            ? $"{Math.Round(query?.DurationMs ?? 0).ToString(CultureInfo.InvariantCulture)} ms"
            : Count(warning.QueryIds.Length, "time");
        var name = warning.Kind switch
        {
            WarningKind.NPlusOne => "N+1",
            WarningKind.Duplicate => "duplicate",
            _ => "slow",
        };
        var where = query?.Origin is [var frame, ..] ? $"{frame.File}:{frame.Line.ToString(CultureInfo.InvariantCulture)}" : "";
        var advice = warning.Kind == WarningKind.NPlusOne ? Advice(fixes.GetValueOrDefault(query?.Id ?? "")) : null;
        return (name, $"{Subject(profile, query)}, {amount}", where, advice);
    }

    /// <summary>What ran a query, such as Posts.ToListAsync; without an operation, its table.</summary>
    public static string Subject(Profile profile, QueryRecord? query) =>
        query?.OpId is { } opId && profile.Operations.FirstOrDefault(op => op.Id == opId) is { } operation
            ? (operation.Model is null ? operation.Action : $"{operation.Model}.{operation.Action}")
            : (query is null ? null : SqlShape.MainTable(query.Sql)) ?? ShortSql(query?.Sql ?? "");

    public static string? Advice(N1Fix? fix) => fix is { Confidence: not FixConfidence.Low, Options: [var best, ..] }
        ? $"→ {best.Short}: {Count(best.Queries, "query", "queries")} instead of {best.Instead.ToString(CultureInfo.InvariantCulture)}"
        : null;

    public static string ShortSql(string sql, int length = 40)
    {
        var line = string.Join(' ', sql.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
        return line.Length > length ? line[..(length - 1)] + "…" : line;
    }

    /// <summary>The panel's address on each server address this machine can open it at.</summary>
    public static IEnumerable<string> Panel(IEnumerable<string> serverAddresses, string basePath) =>
        serverAddresses
            .Select(address => BindingAddress.Parse(address))
            .Select(binding => binding.Host switch
            {
                "localhost" or "127.0.0.1" or "[::1]" => binding.Host,
                // Kestrel's ways of saying "every interface".
                "0.0.0.0" or "[::]" or "+" or "*" => "localhost",
                // The panel answers only to a local Host header.
                _ => null,
            } is { } host ? $"{binding.Scheme}://{host}:{binding.Port.ToString(CultureInfo.InvariantCulture)}{basePath}" : null)
            .OfType<string>()
            .Distinct()
            .Select(url => $"{Prefix} {url}");

    private static string Count(int n, string one, string? many = null) =>
        $"{n.ToString("N0", CultureInfo.InvariantCulture)} {(n == 1 ? one : many ?? one + "s")}";

    private static string Ms(double ms) => ms.ToString(CultureInfo.InvariantCulture);
}
