using EFQueryProfiler.Analysis;
using EFQueryProfiler.Output;
using EFQueryProfiler.Storage;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace EFQueryProfiler.Capture;

internal sealed class QueryProfilerMiddleware(
    RequestDelegate next,
    ProfileContext profiles,
    ProfileHistory history,
    ProfileLimits limits,
    ProfileTerminal terminal,
    TimeProvider time,
    IOptions<QueryProfilerOptions> options)
{
    public const string TokenHeader = "X-Debug-Token";

    private readonly QueryProfilerOptions _options = options.Value;
    private readonly PathString _basePath = options.Value.BasePath;
    private int _active;

    public async Task InvokeAsync(HttpContext context)
    {
        if (context.Request.Path.StartsWithSegments(_basePath) || !TryStartProfile())
        {
            await next(context);
            return;
        }

        try
        {
            await ProfileAsync(context);
        }
        finally
        {
            Interlocked.Decrement(ref _active);
        }
    }

    private bool TryStartProfile()
    {
        if (Interlocked.Increment(ref _active) <= limits.ActiveProfiles)
            return true;
        Interlocked.Decrement(ref _active);
        return false;
    }

    private async Task ProfileAsync(HttpContext context)
    {
        var request = context.Request;
        var kind = request.Headers.Accept.ToString().Contains("text/html") ? ProfileKind.Document : ProfileKind.Api;
        // The query string is left out: it often carries tokens and other values.
        var recorder = new ProfileRecorder(kind, request.Method, request.PathBase + request.Path, limits, time);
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
            var profile = recorder.Complete(context, outcome);
            profile = profile with { Warnings = ProfileAnalyzer.Analyze(profile, _options) };
            history.Add(profile);
            terminal.Write(profile);
        }
    }
}
