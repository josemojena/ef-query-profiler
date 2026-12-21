using EFQueryProfiler.Storage;

namespace EFQueryProfiler.Tests.Storage;

public sealed class ProfileEventsTests
{
    [Fact]
    public void Every_subscriber_gets_every_event_in_order()
    {
        var events = new ProfileEvents(new ProfileLimits());
        using var first = events.Subscribe()!;
        using var second = events.Subscribe()!;

        for (var i = 0; i < 3; i++)
            events.Publish(ProfileEventKind.Clear);

        Assert.Equal([1L, 2L, 3L], Drain(first));
        Assert.Equal([1L, 2L, 3L], Drain(second));
    }

    [Fact]
    public async Task A_stalled_subscriber_keeps_only_the_newest_events_and_never_holds_up_the_others()
    {
        var events = new ProfileEvents(new ProfileLimits { StreamBuffer = 10 });
        using var reading = events.Subscribe()!;
        using var stalled = events.Subscribe()!;
        var read = new List<long>();

        await Task.Run(() =>
        {
            for (var i = 0; i < 500; i++)
            {
                events.Publish(ProfileEventKind.Clear);
                read.AddRange(Drain(reading));
            }
        }, TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(5), TestContext.Current.CancellationToken);

        Assert.Equal(Enumerable.Range(1, 500).Select(i => (long)i), read);
        Assert.Equal(Enumerable.Range(491, 10).Select(i => (long)i), Drain(stalled));
    }

    [Fact]
    public void Clients_are_limited_and_leaving_frees_the_place()
    {
        var events = new ProfileEvents(new ProfileLimits { StreamClients = 2 });
        var first = events.Subscribe()!;
        using var second = events.Subscribe()!;

        Assert.Null(events.Subscribe());
        first.Dispose();
        using var third = events.Subscribe();

        Assert.NotNull(third);
        Assert.Equal(2, events.Subscribers);
    }

    [Fact]
    public void A_subscriber_learns_the_sequence_it_joined_at()
    {
        var events = new ProfileEvents(new ProfileLimits());
        events.Publish(ProfileEventKind.Clear);
        events.Publish(ProfileEventKind.Clear);

        using var late = events.Subscribe()!;
        events.Publish(ProfileEventKind.Clear);

        Assert.Equal(2, late.Sequence);
        Assert.Equal([3L], Drain(late));
    }

    private static List<long> Drain(ProfileEvents.Subscription subscription)
    {
        var sequences = new List<long>();
        while (subscription.Reader.TryRead(out var published))
            sequences.Add(published.Sequence);
        return sequences;
    }
}
