using System.Collections.Immutable;
using System.Text.Json.Serialization;

namespace EFQueryProfiler.Storage;

/// <summary>A line of a fix's code; <see cref="Added"/> marks what it adds to code the app already has.</summary>
internal sealed record FixLine(string Text, bool? Added = null);

/// <summary>One way to replace a loop of queries: the queries it takes, and those the loop took for the same work.</summary>
internal sealed record FixOption(string Title, string Short, ImmutableArray<FixLine> Lines, int Queries, int Instead, string? Note = null);

/// <summary>The value that changed each time; <see cref="Values"/> stays empty unless the app logs parameter values.</summary>
internal sealed record FixVarying(string Path, ImmutableArray<object?> Values, int Count);

/// <summary>The earlier call the loop's values came from: one call per row it returned.</summary>
internal sealed record FixSource(string Operation, OriginFrame? Origin, int Rows);

/// <summary>High with a relation of the model and the call the loop went through; low for a hint that knows neither.</summary>
internal enum FixConfidence
{
    [JsonStringEnumMemberName("high")] High,
    [JsonStringEnumMemberName("medium")] Medium,
    [JsonStringEnumMemberName("low")] Low,
}

/// <summary>What an N+1 repeats, and the code that would replace the loop, best first.</summary>
internal sealed record N1Fix(
    string Operation,
    int Times,
    OriginFrame? Origin,
    FixVarying? Varying,
    FixSource? Source,
    string? Relation,
    ImmutableArray<FixOption> Options,
    string? Note,
    FixConfidence Confidence);
