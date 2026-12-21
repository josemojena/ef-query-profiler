using EFQueryProfiler.Storage;
using EFQueryProfiler.Tests.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace EFQueryProfiler.Tests.Storage;

public sealed class ProfileHistoryTests
{
    [Fact]
    public void The_profile_past_the_limit_pushes_out_the_oldest()
    {
        var history = new ProfileHistory(new ProfileLimits(), new ProfileEvents(new ProfileLimits()));
        var profiles = Enumerable.Range(0, 101).Select(_ => ProfileWith(queries: 0)).ToList();

        profiles.ForEach(history.Add);

        var kept = history.Snapshot();
        Assert.Equal(100, kept.Count);
        Assert.Equal(profiles[100].Token, kept[0].Token);
        Assert.DoesNotContain(kept, p => p.Token == profiles[0].Token);
    }

    [Fact]
    public void The_byte_budget_pushes_out_old_profiles_but_always_keeps_the_newest()
    {
        var history = new ProfileHistory(new ProfileLimits { Bytes = 10_000 }, new ProfileEvents(new ProfileLimits()));
        var small = ProfileWith(queries: 1);
        var big = ProfileWith(queries: 100);

        history.Add(small);
        history.Add(big);

        Assert.Equal(big.Token, Assert.Single(history.Snapshot()).Token);
    }

    [Fact]
    public void Only_the_last_background_runs_are_kept_and_requests_stay()
    {
        var history = new ProfileHistory(new ProfileLimits(), new ProfileEvents(new ProfileLimits()));
        var request = ProfileWith(queries: 0);
        var bursts = Enumerable.Range(0, 21).Select(_ => ProfileWith(queries: 0, ProfileKind.Background)).ToList();

        history.Add(request);
        bursts.ForEach(history.Add);

        var kept = history.Snapshot();
        Assert.Equal(21, kept.Count);
        Assert.Equal(request.Token, kept[^1].Token);
        Assert.DoesNotContain(kept, p => p.Token == bursts[0].Token);
    }

    private static Profile ProfileWith(int queries, ProfileKind kind = ProfileKind.Api)
    {
        var recorder = Recorders.Create();
        recorder.Kind = kind;
        for (var i = 0; i < queries; i++)
            recorder.Begin(Guid.NewGuid(), "SELECT 1");
        return recorder.Complete(new DefaultHttpContext(), ProfileOutcome.Completed);
    }
}
