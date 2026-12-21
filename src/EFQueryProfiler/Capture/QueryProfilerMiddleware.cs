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
    ActiveProfiles active,
    ProfileTerminal terminal,
    TimeProvider time,
    IOptions<QueryProfilerOptions> options)
{
    public const string TokenHeader = "X-Debug-Token";
    public const string ParentHeader = "X-Debug-Parent";
    public const string TimingName = "ef-query-profiler";

    private readonly QueryProfilerOptions _options = options.Value;
    private readonly PathString _basePath = options.Value.BasePath;
    public async Task InvokeAsync(HttpContext context)
    {
        if (context.Request.Path.StartsWithSegments(_basePath))
        {
            await next(context);
            return;
        }

        var request = context.Request;
        var kind = request.Headers.Accept.ToString().Contains("text/html") ? ProfileKind.Document : ProfileKind.Api;
        // The query string is left out: it often carries tokens and other values.
        var recorder = new ProfileRecorder(kind, request.Method, request.PathBase + request.Path, limits, time)
        {
            ParentToken = request.Headers[ParentHeader] is [{ } parent] && IsToken(parent) ? parent : null,
        };
        if (!active.TryAdd(recorder))
        {
            await next(context);
            return;
        }

        try
        {
            await ProfileAsync(context, recorder);
        }
        finally
        {
            active.Remove(recorder);
        }
    }

    private async Task ProfileAsync(HttpContext context, ProfileRecorder recorder)
    {
        context.Response.OnStarting(() =>
        {
            context.Response.Headers[TokenHeader] = recorder.Token;
            // Unlike a response header, Server-Timing reaches the page's own scripts for the document itself.
            context.Response.Headers.Append("Server-Timing", $"{TimingName};desc=\"{recorder.Token}\"");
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

    private static bool IsToken(string value) => value.Length == 6 && value.All(char.IsAsciiHexDigitLower);
}
