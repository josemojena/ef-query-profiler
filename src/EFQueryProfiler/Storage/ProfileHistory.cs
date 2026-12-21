namespace EFQueryProfiler.Storage;

internal sealed class ProfileHistory(ProfileLimits limits)
{
    private readonly Lock _lock = new();
    private readonly List<(Profile Profile, long Bytes)> _newestFirst = [];
    private long _bytes;

    public void Add(Profile profile)
    {
        var bytes = EstimateBytes(profile);
        lock (_lock)
        {
            _newestFirst.Insert(0, (profile, bytes));
            _bytes += bytes;
            while (_newestFirst.Count > 1 && (_newestFirst.Count > limits.Profiles || _bytes > limits.Bytes))
            {
                _bytes -= _newestFirst[^1].Bytes;
                _newestFirst.RemoveAt(_newestFirst.Count - 1);
            }
        }
    }

    public Profile? Find(string token)
    {
        lock (_lock)
            return _newestFirst.Find(entry => entry.Profile.Token == token).Profile;
    }

    public void Clear()
    {
        lock (_lock)
        {
            _newestFirst.Clear();
            _bytes = 0;
        }
    }

    public IReadOnlyList<Profile> Snapshot()
    {
        lock (_lock)
            return [.. _newestFirst.Select(entry => entry.Profile)];
    }

    // Only has to bound memory, not measure it: UTF-16 text plus a flat allowance per object.
    private static long EstimateBytes(Profile profile) =>
        1_024 + profile.Queries.Sum(query => 256 + 2L * query.Sql.Length);
}
