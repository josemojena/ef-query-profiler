using EFQueryProfiler.Analysis;
using EFQueryProfiler.Storage;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.EntityFrameworkCore.Metadata;

namespace EFQueryProfiler.Capture;

internal sealed record RecordedCommand(CommandText Text, DbCommandMethod Method, CommandSource Source, double StartMs)
{
    public QueryOutcome Outcome { get; init; }
    public double? DurationMs { get; init; }
    public double? ReadMs { get; init; }
    public RecordError? Error { get; init; }
    public OriginFrame? Origin { get; init; }
    public int? Operation { get; init; }
    public int? Rows { get; init; }
    public int? ChangedRows { get; init; }
    /// <summary>EF Core stopped reading this query's rows because of an error or a cancellation.</summary>
    public bool ReadInterrupted { get; init; }
    public bool Buffered { get; init; }
    public Type? Context { get; init; }
    public IModel? Model { get; init; }
    public string? Provider { get; init; }

    public QueryRecord ToQueryRecord(string id, string? operationId = null, bool measurable = false) => new()
    {
        Id = id,
        OpId = operationId,
        Sql = Text.Sql,
        Params = Text.Params,
        ParamNames = Text.ParamNames,
        ValuesShown = Text.ValuesShown,
        Context = Context,
        Model = Model,
        Provider = Provider,
        // Only PostgreSQL's plans are read for now; another provider's queries offer no Explain.
        Database = Context is not null && HintAnalyzer.Engine(Provider) == "postgres" ? new DatabaseReference(Context.Name, "postgres", measurable) : null,
        ListSizes = Text.ListSizes,
        Fingerprint = Text.Fingerprint,
        DuplicateKey = Text.DuplicateKey,
        StartMs = Math.Round(StartMs, 2),
        DurationMs = DurationMs is { } duration ? Math.Round(duration, 2) : null,
        ReadMs = ReadMs is { } read ? Math.Round(read, 2) : null,
        Rows = Rows,
        Buffered = Buffered,
        ChangedRows = ChangedRows,
        Outcome = Outcome,
        Error = Error,
        Origin = Origin is { } origin ? [origin] : null,
        Method = Method,
        Source = Source,
    };
}
