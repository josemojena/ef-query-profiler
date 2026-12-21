using EFQueryProfiler.Api;
using EFQueryProfiler.Storage;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Options;

namespace EFQueryProfiler.Capture;

internal sealed class QueryProfilerMiddleware(
    RequestDelegate next,
    ProfileContext profiles,
    ProfileKeeper keeper,
    ProfileLimits limits,
    ActiveProfiles active,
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
        var request = context.Request;
        var preflight = HttpMethods.IsOptions(request.Method) && request.Headers.ContainsKey("Access-Control-Request-Method");
        if (request.Path.StartsWithSegments(_basePath))
        {
            if (preflight)
                await LocalOnlyFilter.PreflightAsync(context);
            else
                await next(context);
            return;
        }
        // The browser's own question before a cross-origin call: no app code runs for it.
        if (preflight)
        {
            await next(context);
            return;
        }

        // A WebSocket, as a Blazor Server circuit or a SignalR hub uses, lasts as long as the page:
        // its queries are bursts between requests, not one request that never ends.
        if (context.WebSockets.IsWebSocketRequest)
        {
            using (profiles.Leave())
                await next(context);
            return;
        }

        var kind = request.Headers.Accept.ToString().Contains("text/html") ? ProfileKind.Document : ProfileKind.Api;
        // The query string is left out: it often carries tokens and other values.
        var recorder = new ProfileRecorder(kind, request.Method, request.PathBase + request.Path, limits, time)
        {
            ParentToken = request.Headers[ParentHeader] is [{ } parent] && IsToken(parent) ? parent : null,
            Measures = _options.MeasurePlans,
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

        var entered = profiles.Enter(recorder);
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
            entered.Dispose();
            var profile = recorder.Complete(context, outcome);
            if (!IsAsset(profile, context.Response))
                keeper.Keep(profile);
        }
    }

    // A page's stylesheets, scripts and images, or the browser revalidating them, would push the
    // requests worth reading out of the history. Told by the response, however the app serves them.
    private static bool IsAsset(Profile profile, HttpResponse response)
    {
        if (profile.Summary is not { QueryCount: 0, UnrecordedQueries: null })
            return false;
        if (response.StatusCode == StatusCodes.Status304NotModified)
            return true;
        var media = response.ContentType?.Split(';')[0].Trim().ToLowerInvariant();
        return media is "text/css" or "text/javascript" or "application/javascript" or "application/wasm"
            || media?.Split('/')[0] is "image" or "font" or "audio" or "video";
    }

    private static bool IsToken(string value) => value.Length == 6 && value.All(char.IsAsciiHexDigitLower);
}
