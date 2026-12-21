namespace EFQueryProfiler.Capture;

// One per app, not static: EF Core's events reach every app in the process, and each must only see its own requests.
internal sealed class ProfileContext
{
    // A request or task the profiler does not record: its queries must not pass for work outside requests.
    private static readonly object Unrecorded = new();

    private readonly AsyncLocal<object?> _current = new();

    public ProfileRecorder? Current => _current.Value as ProfileRecorder;

    /// <summary>Whether a request or a task runs here, recorded or not.</summary>
    public bool Claimed => _current.Value is not null;

    /// <summary>Until the result is disposed, what runs here belongs to <paramref name="recorder"/>, or to nothing recorded.</summary>
    public Restore Enter(ProfileRecorder? recorder)
    {
        var previous = _current.Value;
        _current.Value = recorder ?? Unrecorded;
        return new Restore(this, previous);
    }

    /// <summary>Until the result is disposed, what runs here belongs to no request: it is work between requests.</summary>
    public Restore Leave()
    {
        var previous = _current.Value;
        _current.Value = null;
        return new Restore(this, previous);
    }

    public readonly struct Restore(ProfileContext context, object? previous) : IDisposable
    {
        public void Dispose() => context._current.Value = previous;
    }
}
