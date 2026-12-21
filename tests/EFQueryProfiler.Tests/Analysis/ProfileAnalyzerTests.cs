using System.Collections.Immutable;
using EFQueryProfiler.Analysis;
using EFQueryProfiler.Storage;

namespace EFQueryProfiler.Tests.Analysis;

public sealed class ProfileAnalyzerTests
{
    private static readonly QueryProfilerOptions Options = new();

    [Fact]
    public void Only_queries_at_or_past_the_threshold_are_slow()
    {
        var warnings = Analyze(Query("a", duration: 99.9), Query("b", duration: 100));

        var slow = Assert.Single(warnings);
        Assert.Equal(WarningKind.Slow, slow.Kind);
        Assert.Equal(["q_2"], slow.QueryIds);
    }

    [Theory]
    [InlineData(4, false)]
    [InlineData(5, true)]
    public void Five_reads_of_one_shape_with_different_values_are_one_n_plus_one(int reads, bool expected)
    {
        var warnings = Analyze([.. Enumerable.Range(1, reads).Select(i => Query($"key {i}"))]);

        Assert.Equal(expected, warnings is [{ Kind: WarningKind.NPlusOne, QueryIds.Length: var n }] && n == reads);
        Assert.Equal(expected, warnings.Length == 1);
    }

    [Fact]
    public void The_same_values_twice_is_one_duplicate()
    {
        var warnings = Analyze(Query("A"), Query("B"), Query("A"));

        var duplicate = Assert.Single(warnings);
        Assert.Equal(WarningKind.Duplicate, duplicate.Kind);
        Assert.Equal(["q_1", "q_3"], duplicate.QueryIds);
    }

    [Fact]
    public void Five_identical_calls_are_a_duplicate_rather_than_an_n_plus_one()
    {
        var warnings = Analyze([.. Enumerable.Range(1, 5).Select(_ => Query("A"))]);

        Assert.Equal(WarningKind.Duplicate, Assert.Single(warnings).Kind);
    }

    [Fact]
    public void Without_known_values_the_shape_alone_still_raises_an_n_plus_one()
    {
        var warnings = Analyze([.. Enumerable.Range(1, 5).Select(_ => Query(key: null))]);

        Assert.Equal(WarningKind.NPlusOne, Assert.Single(warnings).Kind);
    }

    [Fact]
    public void A_retry_after_a_failure_is_not_a_duplicate()
    {
        var warnings = Analyze(Query("A", outcome: QueryOutcome.Failed), Query("A"));

        Assert.Empty(warnings);
    }

    [Fact]
    public void Transaction_control_is_never_a_repeat()
    {
        var warnings = Analyze([.. Enumerable.Range(1, 6).Select(_ => Query("A", sql: "SAVEPOINT s1"))]);

        Assert.Empty(warnings);
    }

    [Fact]
    public void Repeats_across_requests_are_not_an_n_plus_one()
    {
        var warnings = Enumerable.Range(1, 5).SelectMany(i => Analyze(Query($"key {i}")));

        Assert.Empty(warnings);
    }

    [Fact]
    public void Commands_past_the_limit_leave_a_truncated_warning()
    {
        var profile = Profile([Query("A")]) with { Summary = new ProfileSummary(1_000, 0, 0, 0, UnrecordedQueries: 1) };

        Assert.Equal(WarningKind.Truncated, Assert.Single(ProfileAnalyzer.Analyze(profile, Options)).Kind);
    }

    private static ImmutableArray<Warning> Analyze(params QueryRecord[] queries) =>
        ProfileAnalyzer.Analyze(Profile(queries), Options);

    private static Profile Profile(QueryRecord[] queries) => new()
    {
        Token = "abc123",
        Kind = ProfileKind.Api,
        Request = new RequestInfo("GET", "/", null, null),
        Outcome = ProfileOutcome.Completed,
        StartedAt = 0,
        DurationMs = 1,
        Framework = new FrameworkInfo("aspnetcore", null),
        Queries = [.. queries.Select((q, i) => q with { Id = $"q_{i + 1}" })],
        Summary = new ProfileSummary(queries.Length, 0, 0, 0, null),
    };

    private static QueryRecord Query(
        string? key, double duration = 1, QueryOutcome outcome = QueryOutcome.Completed, string sql = "SELECT 1 FROM t WHERE id = @id") => new()
    {
        Id = "",
        Sql = sql,
        Fingerprint = SqlShape.Fingerprint(sql),
        DuplicateKey = key,
        StartMs = 0,
        DurationMs = duration,
        Outcome = outcome,
    };
}
