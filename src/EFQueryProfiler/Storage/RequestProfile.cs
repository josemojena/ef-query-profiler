namespace EFQueryProfiler.Storage;

internal enum ProfileOutcome
{
    Completed,
    Failed,
    Cancelled,
}

internal sealed record RequestProfile(
    string Token,
    string Method,
    string? Route,
    string? Handler,
    int? Status,
    ProfileOutcome Outcome,
    DateTimeOffset StartedAt,
    double DurationMs);
