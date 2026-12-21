using EFQueryProfiler.Capture;
using EFQueryProfiler.Storage;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace EFQueryProfiler.Tests.Storage;

public sealed class RequestProfileTests
{
    [Fact]
    public void Overlapping_commands_count_once_in_the_database_time()
    {
        var profile = ProfileWith(Command(start: 20, duration: 40), Command(start: 0, duration: 40), Command(start: 100, duration: 10));

        Assert.Equal(90, profile.SummedCommandMs);
        Assert.Equal(70, profile.DatabaseMs);
    }

    [Fact]
    public void A_command_without_an_end_stays_incomplete_once_the_profile_is_closed()
    {
        var recorder = new ProfileRecorder("GET", TimeProvider.System);
        var id = Guid.NewGuid();
        recorder.BeginCommand(id, "SELECT 1", DbCommandMethod.ExecuteReader, CommandSource.LinqQuery);

        var profile = recorder.Complete(new DefaultHttpContext(), ProfileOutcome.Completed);
        recorder.UpdateCommand(id, command => command with { Outcome = CommandOutcome.Completed });
        recorder.BeginCommand(Guid.NewGuid(), "SELECT 2", DbCommandMethod.ExecuteReader, CommandSource.LinqQuery);

        var command = Assert.Single(profile.Commands);
        Assert.Equal(CommandOutcome.Incomplete, command.Outcome);
        Assert.Null(command.DurationMs);
    }

    private static RecordedCommand Command(double start, double duration) =>
        new("SELECT 1", DbCommandMethod.ExecuteReader, CommandSource.LinqQuery, start) { DurationMs = duration };

    private static RequestProfile ProfileWith(params RecordedCommand[] commands) =>
        new("abc123", "GET", "/", null, 200, ProfileOutcome.Completed, DateTimeOffset.UnixEpoch, 200, commands);
}
