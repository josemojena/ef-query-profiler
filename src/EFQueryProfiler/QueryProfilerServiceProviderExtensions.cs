using EFQueryProfiler.Capture;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>Profiles work that no request starts.</summary>
public static class QueryProfilerServiceProviderExtensions
{
    extension(IServiceProvider services)
    {
        /// <summary>
        /// Runs <paramref name="task"/> in a service scope of its own and records its queries as one
        /// profile named <paramref name="name"/>, as a request has: one per job of a worker, one per
        /// run of a scheduled job. Without the profiler on, it only runs it in its scope.
        /// </summary>
        public async Task ProfileTaskAsync(string name, Func<IServiceProvider, CancellationToken, Task> task, CancellationToken cancellationToken)
        {
            ArgumentNullException.ThrowIfNull(task);
            await services.ProfileTaskAsync(name, async (scope, ct) =>
            {
                await task(scope, ct);
                return true;
            }, cancellationToken);
        }

        /// <inheritdoc cref="ProfileTaskAsync(IServiceProvider, string, Func{IServiceProvider, CancellationToken, Task}, CancellationToken)"/>
        public Task<T> ProfileTaskAsync<T>(string name, Func<IServiceProvider, CancellationToken, Task<T>> task, CancellationToken cancellationToken)
        {
            ArgumentException.ThrowIfNullOrWhiteSpace(name);
            ArgumentNullException.ThrowIfNull(task);
            return services.GetService<ProfileTasks>() is { } tasks
                ? tasks.RunAsync(name, task, cancellationToken)
                : ProfileTasks.InScopeAsync(services.GetRequiredService<IServiceScopeFactory>(), task, cancellationToken);
        }
    }
}
