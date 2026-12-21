namespace EFQueryProfiler;

/// <summary>Names the queries of a piece of work in the profiler.</summary>
public static class QueryProfiler
{
    private static readonly AsyncLocal<OperationScope?> CurrentScope = new();

    internal static OperationScope? CurrentOperation => CurrentScope.Value;

    /// <summary>
    /// Groups the queries run until the scope is disposed into one operation with this name, as
    /// <c>using var _ = QueryProfiler.BeginOperation("Users.List");</c>. Scopes nest; the innermost
    /// names the queries. Like any async-local value, a scope begun inside an async method ends
    /// with that method. Costs next to nothing when the profiler is off.
    /// </summary>
    public static IDisposable BeginOperation(string name)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(name);
        var scope = new OperationScope(name, CurrentScope.Value);
        CurrentScope.Value = scope;
        return scope;
    }

    internal sealed class OperationScope(string name, OperationScope? parent) : IDisposable
    {
        public string Name { get; } = name;

        public void Dispose()
        {
            if (CurrentScope.Value == this)
                CurrentScope.Value = parent;
        }
    }
}
