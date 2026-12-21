using EFQueryProfiler.Storage;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace EFQueryProfiler.Capture;

internal sealed class QueryProfilerMiddleware(
    RequestDelegate next,
    ProfileContext profiles,
    ProfileHistory history,
    TimeProvider time,
    IOptions<QueryProfilerOptions> options)
{
    public const string TokenHeader = "X-Debug-Token";

    private readonly PathString _basePath = options.Value.BasePath;

    public async Task InvokeAsync(HttpContext context)
    {
        if (context.Request.Path.StartsWithSegments(_basePath))
        {
            await next(context);
            return;
        }

        var recorder = new ProfileRecorder(context.Request.Method, time);
        context.Response.OnStarting(() =>
        {
            context.Response.Headers[TokenHeader] = recorder.Token;
            return Task.CompletedTask;
        });

        var previous = profiles.Current;
        profiles.Current = recorder;
        var outcome = ProfileOutcome.Failed;
        try
        {
            await next(context);
            outcome = context.RequestAborted.IsCancellationRequested ? ProfileOutcome.Cancelled : ProfileOutcome.Completed;
        }
        catch (OperationCanceledException) when (context.RequestAborted.IsCancellationRequested)
        {
            outcome = ProfileOutcome.Cancelled;
            throw;
        }
        finally
        {
            profiles.Current = previous;
            history.Add(recorder.Complete(context, outcome));
        }
    }
}
