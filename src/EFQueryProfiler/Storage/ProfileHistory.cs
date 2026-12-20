namespace EFQueryProfiler.Storage;

// Unbounded for now; stage 06 caps it by count and by bytes.
internal sealed class ProfileHistory
{
    private readonly Lock _lock = new();
    private readonly List<RequestProfile> _profiles = [];

    public void Add(RequestProfile profile)
    {
        lock (_lock)
            _profiles.Add(profile);
    }

    public IReadOnlyList<RequestProfile> Snapshot()
    {
        lock (_lock)
            return [.. _profiles];
    }
}
