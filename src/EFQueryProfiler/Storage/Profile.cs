using System.Collections.Immutable;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace EFQueryProfiler.Storage;

internal sealed record Profile
{
    public int SchemaVersion => 1;
    public required string Token { get; init; }
    public string? ParentToken { get; init; }
    public required ProfileKind Kind { get; init; }
    public required RequestInfo Request { get; init; }
    public ResponseInfo? Response { get; init; }
    public required ProfileOutcome Outcome { get; init; }
    public required long StartedAt { get; init; }
    public required double DurationMs { get; init; }
    public required FrameworkInfo Framework { get; init; }
    public ImmutableArray<OperationRecord> Operations { get; init; } = [];
    public required ImmutableArray<QueryRecord> Queries { get; init; }
    public ImmutableArray<Warning> Warnings { get; init; } = [];
    public required ProfileSummary Summary { get; init; }
}

internal sealed record RequestInfo(string Method, string Url, string? Route, string? Handler);

internal sealed record ResponseInfo(int Status);

internal sealed record FrameworkInfo(string Name, string? Version);

internal sealed record OperationRecord(string Id, string Action, double StartMs, double? DurationMs, ImmutableArray<string> QueryIds);

internal sealed record QueryRecord
{
    public required string Id { get; init; }
    public required string Sql { get; init; }
    public ImmutableArray<object?> Params { get; init; } = [];
    public required string Fingerprint { get; init; }
    public required double StartMs { get; init; }
    public double? DurationMs { get; init; }
    public double? ReadMs { get; init; }
    public required QueryOutcome Outcome { get; init; }
    public RecordError? Error { get; init; }
    /// <summary>The app's line that ran the query, innermost only: frames further out may be stale.</summary>
    public ImmutableArray<OriginFrame>? Origin { get; init; }
    [JsonIgnore] public string? DuplicateKey { get; init; }
    [JsonIgnore] public DbCommandMethod Method { get; init; }
    [JsonIgnore] public CommandSource Source { get; init; }
}

internal sealed record RecordError(string Message, string? Code);

/// <summary>A line of the app's code; <see cref="File"/> is relative to the project root, with forward slashes.</summary>
internal sealed record OriginFrame(string File, int Line, int? Column, string? Fn);

internal sealed record Warning(WarningKind Kind, ImmutableArray<string> QueryIds, string? Fingerprint = null);

internal sealed record ProfileSummary(int QueryCount, double DbTimeMs, int OperationCount, int ErrorCount, int? UnrecordedQueries);

internal enum ProfileKind
{
    [JsonStringEnumMemberName("document")] Document,
    [JsonStringEnumMemberName("api")] Api,
}

internal enum ProfileOutcome
{
    [JsonStringEnumMemberName("completed")] Completed,
    [JsonStringEnumMemberName("failed")] Failed,
    [JsonStringEnumMemberName("cancelled")] Cancelled,
}

internal enum QueryOutcome
{
    [JsonStringEnumMemberName("incomplete")] Incomplete,
    [JsonStringEnumMemberName("completed")] Completed,
    [JsonStringEnumMemberName("failed")] Failed,
    [JsonStringEnumMemberName("cancelled")] Cancelled,
}

internal enum WarningKind
{
    [JsonStringEnumMemberName("n+1")] NPlusOne,
    [JsonStringEnumMemberName("slow")] Slow,
    [JsonStringEnumMemberName("duplicate")] Duplicate,
    [JsonStringEnumMemberName("truncated")] Truncated,
}
