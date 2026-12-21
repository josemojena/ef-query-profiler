using System.Net.ServerSentEvents;
using System.Runtime.CompilerServices;
using System.Text.Json;
using EFQueryProfiler.Storage;

namespace EFQueryProfiler.Api;

internal static class ProfileStream
{
    public static async IAsyncEnumerable<SseItem<string>> ReadAsync(
        ProfileEvents events,
        ProfileEvents.Subscription subscription,
        TimeSpan heartbeat,
        [EnumeratorCancellation] CancellationToken cancellationToken,
        CancellationToken stopping = default)
    {
        using var ends = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken, stopping);
        cancellationToken = ends.Token;
        using (subscription)
        {
            var ready = new StreamReady(subscription.Sequence, events.Instance);
            yield return new SseItem<string>(JsonSerializer.Serialize(ready, ProfileJson.Default.StreamReady), "ready")
            {
                EventId = subscription.Sequence.ToString(),
            };

            while (true)
            {
                var available = await WaitAsync(subscription.Reader, heartbeat, cancellationToken);
                if (available is null)
                {
                    yield return new SseItem<string>("", "ping");
                    continue;
                }
                if (available is false || stopping.IsCancellationRequested)
                    yield break;

                while (subscription.Reader.TryRead(out var published))
                    yield return ToItem(published);
            }
        }
    }

    // Null when the heartbeat interval passes with nothing to send.
    private static async Task<bool?> WaitAsync(
        System.Threading.Channels.ChannelReader<ProfileEvent> reader, TimeSpan heartbeat, CancellationToken cancellationToken)
    {
        using var interval = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        interval.CancelAfter(heartbeat);
        try
        {
            return await reader.WaitToReadAsync(interval.Token);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return null;
        }
        catch (OperationCanceledException)
        {
            return false;
        }
    }

    private static SseItem<string> ToItem(ProfileEvent published) => published.Kind switch
    {
        ProfileEventKind.Profile => new SseItem<string>(
            JsonSerializer.Serialize(published.Item!, ProfileJson.Default.ProfileListItem), "profile")
        {
            EventId = published.Sequence.ToString(),
        },
        _ => new SseItem<string>(
            JsonSerializer.Serialize(new StreamCleared(published.Sequence), ProfileJson.Default.StreamCleared), "clear")
        {
            EventId = published.Sequence.ToString(),
        },
    };
}
