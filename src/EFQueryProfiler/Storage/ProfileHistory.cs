using EFQueryProfiler.Api;

namespace EFQueryProfiler.Storage;

internal sealed class ProfileHistory(ProfileLimits limits, ProfileEvents events)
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
            if (profile.Kind == ProfileKind.Background
                && _newestFirst.FindLastIndex(entry => entry.Profile.Kind == ProfileKind.Background) is var oldest and >= 0
                && _newestFirst.Count(entry => entry.Profile.Kind == ProfileKind.Background) > limits.BackgroundProfiles)
            {
                _bytes -= _newestFirst[oldest].Bytes;
                _newestFirst.RemoveAt(oldest);
            }
            while (_newestFirst.Count > 1 && (_newestFirst.Count > limits.Profiles || _bytes > limits.Bytes))
            {
                _bytes -= _newestFirst[^1].Bytes;
                _newestFirst.RemoveAt(_newestFirst.Count - 1);
            }
            events.Publish(ProfileEventKind.Profile, ProfileListItem.From(profile));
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
            events.Publish(ProfileEventKind.Clear);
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
