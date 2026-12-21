namespace EFQueryProfiler;

internal sealed record ProfileLimits
{
    public int Profiles { get; init; } = 100;
    public int ActiveProfiles { get; init; } = 100;
    public int QueriesPerProfile { get; init; } = 1_000;
    public int SqlLength { get; init; } = 10_000;
    public long Bytes { get; init; } = 32 * 1024 * 1024;
}
