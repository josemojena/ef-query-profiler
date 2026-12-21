using EFQueryProfiler.Api;
using EFQueryProfiler.Storage;

namespace EFQueryProfiler.Tests.Api;

public sealed class ProfilerStatsTests
{
    [Fact]
    public void Operations_add_up_by_model_or_by_name_when_they_have_none()
    {
        Profile[] profiles =
        [
            With(Op("Posts", "ToListAsync", 2), Op("Posts", "CountAsync", 1.5), Op(null, "SaveChangesAsync", 4)),
            With(Op("Posts", "ToListAsync", null), Op("Users", "FindAsync", 1)),
        ];

        var models = ProfilerStatsBuilder.Build(profiles).Models;

        Assert.Equal(
            [new ModelStat("SaveChangesAsync", 1, 4), new ModelStat("Posts", 3, 3.5), new ModelStat("Users", 1, 1)],
            models);
    }

    private static OperationRecord Op(string? model, string action, double? durationMs) =>
        new("op_1", model, action, 0, durationMs, null, null, []);

    private static Profile With(params OperationRecord[] operations) => new()
    {
        Token = "a1b2c3",
        Kind = ProfileKind.Api,
        Request = new RequestInfo("GET", "/", null, null),
        Outcome = ProfileOutcome.Completed,
        StartedAt = 0,
        DurationMs = 10,
        Framework = new FrameworkInfo("aspnetcore", null),
        Operations = [.. operations],
        Queries = [],
        Summary = new ProfileSummary(0, 0, operations.Length, 0, null),
    };
}
