using System.Security.Cryptography;
using System.Threading.Channels;
using EFQueryProfiler.Api;

namespace EFQueryProfiler.Storage;

internal enum ProfileEventKind
{
    Profile,
    Clear,
}

internal sealed record ProfileEvent(long Sequence, ProfileEventKind Kind, ProfileListItem? Item);

internal sealed class ProfileEvents(ProfileLimits limits)
{
    private readonly Lock _lock = new();
    private readonly HashSet<Subscription> _subscriptions = [];
    private long _sequence;

    // Tells a reconnecting client that the process restarted and its sequence numbers start over.
    public string Instance { get; } = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(4));

    public int Subscribers
    {
        get
        {
            lock (_lock)
                return _subscriptions.Count;
        }
    }

    public Subscription? Subscribe()
    {
        lock (_lock)
        {
            if (_subscriptions.Count >= limits.StreamClients)
                return null;
            var subscription = new Subscription(this, _sequence, limits.StreamBuffer);
            _subscriptions.Add(subscription);
            return subscription;
        }
    }

    // Never waits for a reader: a full buffer drops its oldest event, and the gap in sequences tells the client.
    public void Publish(ProfileEventKind kind, ProfileListItem? item = null)
    {
        lock (_lock)
        {
            var published = new ProfileEvent(++_sequence, kind, item);
            foreach (var subscription in _subscriptions)
                subscription.Writer.TryWrite(published);
        }
    }

    private void Remove(Subscription subscription)
    {
        lock (_lock)
            _subscriptions.Remove(subscription);
    }

    internal sealed class Subscription : IDisposable
    {
        private readonly ProfileEvents _owner;
        private readonly Channel<ProfileEvent> _channel;

        public Subscription(ProfileEvents owner, long sequence, int capacity)
        {
            _owner = owner;
            Sequence = sequence;
            _channel = Channel.CreateBounded<ProfileEvent>(new BoundedChannelOptions(capacity)
            {
                FullMode = BoundedChannelFullMode.DropOldest,
                SingleReader = true,
            });
        }

        public long Sequence { get; }
        public ChannelReader<ProfileEvent> Reader => _channel.Reader;
        internal ChannelWriter<ProfileEvent> Writer => _channel.Writer;

        public void Dispose()
        {
            _owner.Remove(this);
            _channel.Writer.TryComplete();
        }
    }
}
