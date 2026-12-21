namespace EFQueryProfiler.Capture;

// One per app, not static: EF Core's events reach every app in the process, and each must only see its own requests.
internal sealed class ProfileContext
{
    private readonly AsyncLocal<ProfileRecorder?> _current = new();

    public ProfileRecorder? Current
    {
        get => _current.Value;
        set => _current.Value = value;
    }
}
