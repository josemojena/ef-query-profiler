using EFQueryProfiler.Api;

namespace EFQueryProfiler.Storage;

internal sealed class ProfileHistory(ProfileLimits limits, ProfileEvents events)
{
    private readonly Lock _lock = new();
    private readonly List<(Profile Profile, long Bytes)> _newestFirst = [];
    // Only for the profiles another process sent: this process's own have no revision.
    private readonly Dictionary<string, int> _revisions = [];
    private long _bytes;

    public void Add(Profile profile)
    {
        var bytes = EstimateBytes(profile);
        lock (_lock)
            Insert(profile, bytes);
    }

    /// <summary>
    /// Keeps a profile another process sent, unless one with its token is kept already at this
    /// revision or a later one, or is this process's own. Says whether it kept it.
    /// </summary>
    public bool Receive(Profile profile, int revision)
    {
        var bytes = EstimateBytes(profile);
        lock (_lock)
        {
            var index = _newestFirst.FindIndex(entry => entry.Profile.Token == profile.Token);
            if (index < 0)
                Insert(profile, bytes);
            else if (_revisions.TryGetValue(profile.Token, out var kept) && kept < revision)
            {
                _bytes += bytes - _newestFirst[index].Bytes;
                _newestFirst[index] = (profile, bytes);
                events.Publish(ProfileEventKind.Profile, ProfileListItem.From(profile));
            }
            else
                return false;
            _revisions[profile.Token] = revision;
            return true;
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
            _revisions.Clear();
            _bytes = 0;
            events.Publish(ProfileEventKind.Clear);
        }
    }

    public IReadOnlyList<Profile> Snapshot()
    {
        lock (_lock)
            return [.. _newestFirst.Select(entry => entry.Profile)];
    }

    private void Insert(Profile profile, long bytes)
    {
        _newestFirst.Insert(0, (profile, bytes));
        _bytes += bytes;
        if (profile.Kind == ProfileKind.Background
            && _newestFirst.Count(entry => entry.Profile.Kind == ProfileKind.Background) > limits.BackgroundProfiles)
            RemoveAt(_newestFirst.FindLastIndex(entry => entry.Profile.Kind == ProfileKind.Background));
        while (_newestFirst.Count > 1 && (_newestFirst.Count > limits.Profiles || _bytes > limits.Bytes))
            RemoveAt(_newestFirst.Count - 1);
        events.Publish(ProfileEventKind.Profile, ProfileListItem.From(profile));
    }

    private void RemoveAt(int index)
    {
        _bytes -= _newestFirst[index].Bytes;
        _revisions.Remove(_newestFirst[index].Profile.Token);
        _newestFirst.RemoveAt(index);
    }

    // Only has to bound memory, not measure it: UTF-16 text plus a flat allowance per object.
    private static long EstimateBytes(Profile profile) =>
        1_024 + profile.Queries.Sum(query => 256 + 2L * query.Sql.Length);
}
