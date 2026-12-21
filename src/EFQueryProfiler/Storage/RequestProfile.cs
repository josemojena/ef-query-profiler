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
    double DurationMs,
    IReadOnlyList<RecordedCommand> Commands)
{
    public double SummedCommandMs => Commands.Sum(c => c.DurationMs ?? 0);

    public double DatabaseMs
    {
        get
        {
            var (total, busyUntil) = (0.0, 0.0);
            foreach (var command in Commands.OrderBy(c => c.StartMs))
            {
                var end = command.StartMs + (command.DurationMs ?? 0);
                total += Math.Max(0, end - Math.Max(command.StartMs, busyUntil));
                busyUntil = Math.Max(busyUntil, end);
            }
            return total;
        }
    }
}
