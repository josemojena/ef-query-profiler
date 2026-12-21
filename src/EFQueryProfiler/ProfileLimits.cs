namespace EFQueryProfiler;

internal sealed record ProfileLimits
{
    public int Profiles { get; init; } = 100;
    /// <summary>A job that runs every second would otherwise push every request out.</summary>
    public int BackgroundProfiles { get; init; } = 20;
    public TimeSpan BackgroundIdle { get; init; } = TimeSpan.FromMilliseconds(200);
    public int ActiveProfiles { get; init; } = 100;
    public int QueriesPerProfile { get; init; } = 1_000;
    public int SqlLength { get; init; } = 10_000;
    public long Bytes { get; init; } = 32 * 1024 * 1024;
    public int StreamClients { get; init; } = 16;
    public int StreamBuffer { get; init; } = 256;
    public TimeSpan StreamHeartbeat { get; init; } = TimeSpan.FromSeconds(15);
}
