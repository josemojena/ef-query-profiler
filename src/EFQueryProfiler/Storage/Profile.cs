using System.Collections.Immutable;
using System.Data.Common;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Metadata;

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
    /// <summary>Sent by another process: this one cannot ask the database about its queries.</summary>
    public bool? Received { get; init; }
}

internal sealed record RequestInfo(string Method, string Url, string? Route, string? Handler);

internal sealed record ResponseInfo(int Status);

internal sealed record FrameworkInfo(string Name, string? Version);

/// <summary>
/// One call of the app into EF Core, such as a ToListAsync() or a SaveChangesAsync(), and the
/// commands it ran; or a scope the app named with QueryProfiler.BeginOperation().
/// </summary>
/// <param name="Model">The table the operation reads or changes first; none for SaveChanges, which may change several.</param>
/// <param name="DurationMs">From its first command's start to its last's end, reading included.</param>
internal sealed record OperationRecord(
    string Id,
    string? Model,
    string Action,
    double StartMs,
    double? DurationMs,
    RecordError? Error,
    ImmutableArray<OriginFrame>? Origin,
    ImmutableArray<string> QueryIds);

internal sealed record QueryRecord
{
    public required string Id { get; init; }
    public string? OpId { get; init; }
    public required string Sql { get; init; }
    public ImmutableArray<object?> Params { get; init; } = [];
    public required string Fingerprint { get; init; }
    public required double StartMs { get; init; }
    public double? DurationMs { get; init; }
    /// <summary>
    /// From the end of the execution to the reader's disposal: the provider reading rows and EF Core
    /// building objects from them, interleaved, plus the app's own work between rows when it streams them.
    /// </summary>
    public double? ReadMs { get; init; }
    /// <summary>The rows the database sent, known only when the app read them all.</summary>
    public int? Rows { get; init; }
    /// <summary>EF Core copied the rows before the app read them, so their count is unknown even when it read them all.</summary>
    [JsonIgnore] public bool Buffered { get; init; }
    /// <summary>The rows a write changed.</summary>
    public int? ChangedRows { get; init; }
    public required QueryOutcome Outcome { get; init; }
    public RecordError? Error { get; init; }
    /// <summary>The database the panel can ask about this query, when it is one it can ask.</summary>
    public DatabaseReference? Database { get; init; }
    /// <summary>The app's line that ran the query, innermost only: frames further out may be stale.</summary>
    public ImmutableArray<OriginFrame>? Origin { get; init; }
    [JsonIgnore] public string? DuplicateKey { get; init; }
    [JsonIgnore] public ImmutableArray<string> ParamNames { get; init; } = [];
    /// <summary>Whether the SQL keeps its text literals and the parameters their values.</summary>
    [JsonIgnore] public bool ValuesShown { get; init; }
    /// <summary>The DbContext that ran it, whose model names the tables and relations behind the SQL.</summary>
    [JsonIgnore] public Type? Context { get; init; }
    [JsonIgnore] public IModel? Model { get; init; }
    /// <summary>The EF Core provider's name, as Npgsql.EntityFrameworkCore.PostgreSQL.</summary>
    [JsonIgnore] public string? Provider { get; init; }
    [JsonIgnore] public ImmutableDictionary<string, int> ListSizes { get; init; } = ImmutableDictionary<string, int>.Empty;
    [JsonIgnore] public DbCommandMethod Method { get; init; }
    [JsonIgnore] public CommandSource Source { get; init; }
}

/// <param name="Id">The DbContext that ran the query, whose connection settings the panel's questions copy.</param>
/// <param name="Measurable">Whether the query may be run to measure it.</param>
internal sealed record DatabaseReference(string Id, string Provider, bool Measurable);

internal sealed record RecordError(string Message, string? Code)
{
    public static RecordError From(Exception exception) => new(exception.GetType().Name, (exception as DbException)?.SqlState);
}

/// <summary>A line of the app's code; <see cref="File"/> is relative to the project root, with forward slashes.</summary>
internal sealed record OriginFrame(string File, int Line, int? Column, string? Fn);

internal sealed record Warning(WarningKind Kind, ImmutableArray<string> QueryIds, string? Fingerprint = null);

internal sealed record ProfileSummary(int QueryCount, double DbTimeMs, int OperationCount, int ErrorCount, int? UnrecordedQueries);

internal enum ProfileKind
{
    [JsonStringEnumMemberName("document")] Document,
    [JsonStringEnumMemberName("api")] Api,
    /// <summary>A process that never served: everything it did.</summary>
    [JsonStringEnumMemberName("script")] Script,
    /// <summary>What the app did before it served.</summary>
    [JsonStringEnumMemberName("startup")] Startup,
    /// <summary>One run of ProfileTaskAsync().</summary>
    [JsonStringEnumMemberName("task")] Task,
    /// <summary>Queries outside any request, until a while passes with none.</summary>
    [JsonStringEnumMemberName("background")] Background,
}

internal enum ProfileOutcome
{
    [JsonStringEnumMemberName("completed")] Completed,
    [JsonStringEnumMemberName("failed")] Failed,
    [JsonStringEnumMemberName("cancelled")] Cancelled,
    /// <summary>A snapshot of a profile still recording, sent by another process.</summary>
    [JsonStringEnumMemberName("running")] Running,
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
