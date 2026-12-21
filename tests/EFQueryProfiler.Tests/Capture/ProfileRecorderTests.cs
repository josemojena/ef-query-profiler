using EFQueryProfiler.Storage;
using EFQueryProfiler.Tests.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace EFQueryProfiler.Tests.Capture;

public sealed class ProfileRecorderTests
{
    [Fact]
    public void A_command_without_an_end_stays_incomplete_once_the_profile_is_closed()
    {
        var recorder = Recorders.Create();
        var id = Guid.NewGuid();
        recorder.BeginCommand(id, "SELECT 1", DbCommandMethod.ExecuteReader, CommandSource.LinqQuery);

        var profile = recorder.Complete(new DefaultHttpContext(), ProfileOutcome.Completed);
        recorder.UpdateCommand(id, command => command with { Outcome = QueryOutcome.Completed });
        recorder.BeginCommand(Guid.NewGuid(), "SELECT 2", DbCommandMethod.ExecuteReader, CommandSource.LinqQuery);

        var query = Assert.Single(profile.Queries);
        Assert.Equal(QueryOutcome.Incomplete, query.Outcome);
        Assert.Null(query.DurationMs);
    }

    [Fact]
    public void Commands_past_the_limit_are_counted_but_not_kept()
    {
        var recorder = Recorders.Create(new ProfileLimits { QueriesPerProfile = 3 });

        for (var i = 0; i < 5; i++)
            recorder.BeginCommand(Guid.NewGuid(), $"SELECT {i}", DbCommandMethod.ExecuteReader, CommandSource.LinqQuery);
        var profile = recorder.Complete(new DefaultHttpContext(), ProfileOutcome.Completed);

        Assert.Equal(["q_1", "q_2", "q_3"], profile.Queries.Select(q => q.Id));
        Assert.Equal(2, profile.Summary.UnrecordedQueries);
        Assert.Equal(WarningKind.Truncated, Assert.Single(profile.Warnings).Kind);
    }

    [Fact]
    public void Long_sql_is_cut_but_keeps_the_fingerprint_of_the_whole_statement()
    {
        var recorder = Recorders.Create(new ProfileLimits { SqlLength = 20 });
        var sql = "SELECT u.\"Id\" FROM \"Users\" AS u WHERE u.\"Id\" = @id";

        recorder.BeginCommand(Guid.NewGuid(), sql, DbCommandMethod.ExecuteReader, CommandSource.LinqQuery);
        var query = Assert.Single(recorder.Complete(new DefaultHttpContext(), ProfileOutcome.Completed).Queries);

        Assert.Equal(sql[..20] + "…", query.Sql);
        Assert.Equal(SqlShape.Fingerprint(sql), query.Fingerprint);
    }

    [Fact]
    public void Overlapping_queries_count_once_in_the_database_time()
    {
        QueryRecord[] queries = [Query(start: 20, duration: 40), Query(start: 0, duration: 40), Query(start: 100, duration: 10)];

        Assert.Equal(90, queries.Sum(q => q.DurationMs!.Value));
        Assert.Equal(70, QueryTime.Busy(queries));
    }

    private static QueryRecord Query(double start, double duration) => new()
    {
        Id = "q",
        Sql = "SELECT 1",
        Fingerprint = "f",
        StartMs = start,
        DurationMs = duration,
        Outcome = QueryOutcome.Completed,
        Method = DbCommandMethod.ExecuteReader,
        Source = CommandSource.LinqQuery,
    };
}
