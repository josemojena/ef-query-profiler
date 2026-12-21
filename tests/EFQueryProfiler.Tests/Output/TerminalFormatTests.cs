using System.Collections.Immutable;
using EFQueryProfiler.Analysis;
using EFQueryProfiler.Output;
using EFQueryProfiler.Storage;

namespace EFQueryProfiler.Tests.Output;

public sealed class TerminalFormatTests
{
    private const string PostsSql = "SELECT p.\"Title\" FROM \"Posts\" AS p WHERE p.\"AuthorId\" = @user_Id";

    [Fact]
    public void A_profile_is_one_line_like_query_profiler()
    {
        var profile = Profile(
            [Query("q_1", PostsSql)],
            [new Warning(WarningKind.NPlusOne, ["q_1"])],
            new ProfileSummary(1_234, 3.24, 0, 0, null));

        Assert.Equal(
            "[ef-query-profiler] GET /lab/nplus1 200 · 1,234 queries · 3.24 ms in db · 0 operations · 1 warning · 6.5 ms · abc123",
            TerminalFormat.Profile(profile));
    }

    [Fact]
    public void Warnings_are_aligned_one_per_line_and_name_the_table()
    {
        var profile = Profile(
            [Query("q_1", PostsSql), Query("q_2", "SELECT pg_sleep(1)", duration: 1_002.4)],
            [new Warning(WarningKind.NPlusOne, ["q_1", "q_1", "q_1", "q_1", "q_1", "q_1"]), new Warning(WarningKind.Slow, ["q_2"])]);

        Assert.Equal(
            ["N+1        Posts, 6 times", "slow       SELECT pg_sleep(1), 1002 ms"],
            TerminalFormat.Warnings(profile));
    }

    [Fact]
    public void Past_five_warnings_the_rest_are_counted_and_truncation_is_explained()
    {
        var warnings = Enumerable.Range(1, 7).Select(i => new Warning(WarningKind.Slow, [$"q_{i}"]));
        var profile = Profile(
            [.. Enumerable.Range(1, 7).Select(i => Query($"q_{i}", $"SELECT {i}", duration: 100 + i))],
            [.. warnings, new Warning(WarningKind.Truncated, [])],
            new ProfileSummary(1_000, 0, 0, 0, UnrecordedQueries: 1));

        var lines = TerminalFormat.Warnings(profile);

        Assert.Equal(7, lines.Count);
        Assert.Equal("and 2 more warnings", lines[5]);
        Assert.Equal("1,001 queries: the first 1,000 recorded, the rest only counted", lines[6]);
    }

    private static Profile Profile(QueryRecord[] queries, Warning[] warnings, ProfileSummary? summary = null) => new()
    {
        Token = "abc123",
        Kind = ProfileKind.Api,
        Request = new RequestInfo("GET", "/lab/nplus1", "/lab/nplus1", null),
        Response = new ResponseInfo(200),
        Outcome = ProfileOutcome.Completed,
        StartedAt = 0,
        DurationMs = 6.5,
        Framework = new FrameworkInfo("aspnetcore", null),
        Queries = [.. queries],
        Warnings = [.. warnings],
        Summary = summary ?? new ProfileSummary(queries.Length, 0, 0, 0, null),
    };

    private static QueryRecord Query(string id, string sql, double duration = 1) => new()
    {
        Id = id,
        Sql = sql,
        Fingerprint = SqlShape.Fingerprint(sql),
        StartMs = 0,
        DurationMs = duration,
        Outcome = QueryOutcome.Completed,
    };

    [Fact]
    public void The_panel_is_announced_at_each_address_this_machine_can_open()
    {
        string[] addresses =
        [
            "http://localhost:5080",
            "https://localhost:7080",
            "http://[::]:5080",
            "http://0.0.0.0:5081",
            "http://+:5082",
            "http://127.0.0.1:5083",
            "http://192.168.1.20:5084",
        ];

        Assert.Equal(
            [
                "[ef-query-profiler] http://localhost:5080/_profiler",
                "[ef-query-profiler] https://localhost:7080/_profiler",
                "[ef-query-profiler] http://localhost:5081/_profiler",
                "[ef-query-profiler] http://localhost:5082/_profiler",
                "[ef-query-profiler] http://127.0.0.1:5083/_profiler",
            ],
            TerminalFormat.Panel(addresses, "/_profiler"));
    }
}
