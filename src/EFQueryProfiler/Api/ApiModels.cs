using System.Collections.Immutable;
using EFQueryProfiler.Storage;

namespace EFQueryProfiler.Api;

internal sealed record ProfileListItem(
    int SchemaVersion,
    string Token,
    string? ParentToken,
    ProfileKind Kind,
    RequestInfo Request,
    ResponseInfo? Response,
    ProfileOutcome Outcome,
    long StartedAt,
    double DurationMs,
    FrameworkInfo Framework,
    ProfileSummary Summary,
    int WarningCount)
{
    public static ProfileListItem From(Profile p) => new(
        p.SchemaVersion, p.Token, p.ParentToken, p.Kind, p.Request, p.Response, p.Outcome,
        p.StartedAt, p.DurationMs, p.Framework, p.Summary, p.Warnings.Length);
}

internal sealed record StatementStat(string Fingerprint, string Sql, int Count, double TotalMs, double MaxMs, string Token);

internal sealed record ModelStat(string Model, int Operations, double TotalMs);

internal sealed record RouteStat(string Path, int Requests, int Queries, double DbTimeMs, int Warnings);

internal sealed record ProfilerStats(
    int Profiles,
    ImmutableDictionary<string, int> Kinds,
    ImmutableArray<StatementStat> Slowest,
    ImmutableArray<StatementStat> Repeated,
    ImmutableArray<ModelStat> Models,
    ImmutableArray<RouteStat> Routes);

/// <param name="Root">Where origins' paths start, so the panel can open them in an editor. Only local pages see it.</param>
internal sealed record ProfilerMeta(int SchemaVersion, string? Version, string BasePath, double SlowQueryMs, int NPlusOneThreshold, string Root);

internal sealed record ApiError(string Error);

internal sealed record PageRequest(string? Url);

internal sealed record PageCreated(string Token);

internal sealed record StreamReady(long Sequence, string Instance);

internal sealed record StreamCleared(long Sequence);
