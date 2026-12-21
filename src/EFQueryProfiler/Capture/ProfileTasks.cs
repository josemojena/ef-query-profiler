using EFQueryProfiler.Storage;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace EFQueryProfiler.Capture;

internal sealed class ProfileTasks(
    IServiceScopeFactory scopes,
    EfCoreCommandObserver observer,
    OutsideProfiles outside,
    ProfileContext profiles,
    ActiveProfiles active,
    ProfileKeeper keeper,
    ProfileSender sender,
    ProfileLimits limits,
    TimeProvider time,
    IOptions<QueryProfilerOptions> options)
{
    public async Task<T> RunAsync<T>(string name, Func<IServiceProvider, CancellationToken, Task<T>> task, CancellationToken cancellationToken)
    {
        if (!observer.Started)
            return await InScopeAsync(scopes, task, cancellationToken);

        outside.Serve();
        var recorder = new ProfileRecorder(ProfileKind.Task, "", name, limits, time) { Measures = options.Value.MeasurePlans };
        if (!active.TryAdd(recorder))
        {
            using (profiles.Enter(null))
                return await InScopeAsync(scopes, task, cancellationToken);
        }

        sender.Watch(recorder);
        var outcome = ProfileOutcome.Failed;
        try
        {
            using (profiles.Enter(recorder))
            {
                var result = await InScopeAsync(scopes, task, cancellationToken);
                outcome = ProfileOutcome.Completed;
                return result;
            }
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            outcome = ProfileOutcome.Cancelled;
            throw;
        }
        finally
        {
            active.Remove(recorder);
            sender.Unwatch(recorder);
            keeper.Keep(recorder.Complete(outcome));
        }
    }

    public static async Task<T> InScopeAsync<T>(IServiceScopeFactory scopes, Func<IServiceProvider, CancellationToken, Task<T>> task, CancellationToken cancellationToken)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await task(scope.ServiceProvider, cancellationToken);
    }
}
