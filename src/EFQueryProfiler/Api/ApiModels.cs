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
    int WarningCount,
    bool? Received)
{
    public static ProfileListItem From(Profile p) => new(
        p.SchemaVersion, p.Token, p.ParentToken, p.Kind, p.Request, p.Response, p.Outcome,
        p.StartedAt, p.DurationMs, p.Framework, p.Summary, p.Warnings.Length, p.Received);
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
/// <param name="Findings">The panel can ask for each profile's findings: the hints read from the SQL alone.</param>
/// <param name="Analysis">The panel can ask the database about the whole session.</param>
internal sealed record ProfilerMeta(int SchemaVersion, string? Version, string BasePath, double SlowQueryMs, int NPlusOneThreshold, string Root, bool Findings, bool Analysis);

internal sealed record ApiError(string Error, string? Message = null);

internal sealed record PageRequest(string? Url);

/// <summary>The index to try, by the name the analysis gave it: never SQL.</summary>
internal sealed record TrialRequest(string? Index);

internal sealed record PageCreated(string Token);

internal sealed record StreamReady(long Sequence, string Instance);

internal sealed record StreamCleared(long Sequence);

/// <summary>
/// A profile another process sends to this panel. The same token with a higher revision replaces
/// it: a running profile's snapshots, then its end. A retry sends the same revision again.
/// </summary>
internal sealed record ProfileUpload(int SchemaVersion, int Revision, Profile Profile)
{
    public const int CurrentSchema = 1;
}
