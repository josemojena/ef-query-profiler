using System.Collections.Concurrent;

namespace EFQueryProfiler.Capture;

internal sealed class ActiveProfiles(ProfileLimits limits)
{
    private readonly ConcurrentDictionary<string, ProfileRecorder> _byToken = new();
    private int _count;

    public bool TryAdd(ProfileRecorder recorder)
    {
        if (Interlocked.Increment(ref _count) > limits.ActiveProfiles)
        {
            Interlocked.Decrement(ref _count);
            return false;
        }
        _byToken[recorder.Token] = recorder;
        return true;
    }

    public void Remove(ProfileRecorder recorder)
    {
        _byToken.TryRemove(new KeyValuePair<string, ProfileRecorder>(recorder.Token, recorder));
        Interlocked.Decrement(ref _count);
    }

    public bool Contains(string token) => _byToken.ContainsKey(token);
}
