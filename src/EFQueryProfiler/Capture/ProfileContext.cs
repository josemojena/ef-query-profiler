namespace EFQueryProfiler.Capture;

internal static class ProfileContext
{
    private static readonly AsyncLocal<ProfileRecorder?> CurrentRecorder = new();

    public static ProfileRecorder? Current
    {
        get => CurrentRecorder.Value;
        set => CurrentRecorder.Value = value;
    }
}
