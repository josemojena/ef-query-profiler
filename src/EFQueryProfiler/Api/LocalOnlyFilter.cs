using System.Net;
using Microsoft.AspNetCore.Http;

namespace EFQueryProfiler.Api;

internal sealed class LocalOnlyFilter : IEndpointFilter
{
    public const string ActionHeader = "X-Query-Profiler";

    private static readonly HashSet<string> LocalHosts = new(["localhost", "127.0.0.1", "[::1]"], StringComparer.OrdinalIgnoreCase);
    private static readonly string[] ForwardedHeaders = ["Forwarded", "X-Forwarded-For", "X-Original-For"];

    public ValueTask<object?> InvokeAsync(EndpointFilterInvocationContext invocation, EndpointFilterDelegate next)
    {
        var http = invocation.HttpContext;
        http.Response.Headers.CacheControl = "no-store";

        if (Reject(http) is { } status)
            return ValueTask.FromResult<object?>(TypedResults.StatusCode(status));
        // A page on another site can't send a custom header without a preflight, which only local origins pass.
        if (!HttpMethods.IsGet(http.Request.Method) && !http.Request.Headers.ContainsKey(ActionHeader))
            return ValueTask.FromResult<object?>(TypedResults.StatusCode(StatusCodes.Status403Forbidden));

        AllowOrigin(http);
        return next(invocation);
    }

    /// <summary>Answers a CORS preflight for the profiler's routes, which no endpoint does.</summary>
    public static async Task PreflightAsync(HttpContext http)
    {
        http.Response.Headers.CacheControl = "no-store";
        if (Reject(http) is { } status)
        {
            http.Response.StatusCode = status;
            return;
        }

        AllowOrigin(http);
        http.Response.Headers.AccessControlAllowMethods = "GET, POST, DELETE";
        http.Response.Headers.AccessControlAllowHeaders = $"{ActionHeader}, Content-Type";
        http.Response.Headers.AccessControlMaxAge = "600";
        http.Response.StatusCode = StatusCodes.Status204NoContent;
        await http.Response.CompleteAsync();
    }

    private static int? Reject(HttpContext http)
    {
        if (!IsLocal(http))
            return StatusCodes.Status404NotFound;
        if (http.Request.Headers.Origin is [{ } origin] && !IsLocalOrigin(origin))
            return StatusCodes.Status403Forbidden;
        return null;
    }

    // Only local origins get here: a SPA on another port of this machine may read the profiler.
    private static void AllowOrigin(HttpContext http)
    {
        if (http.Request.Headers.Origin is not [{ } origin])
            return;
        http.Response.Headers.AccessControlAllowOrigin = origin;
        http.Response.Headers.Vary = "Origin";
    }

    private static bool IsLocal(HttpContext http)
    {
        // Behind a proxy every request looks local; trusting one needs explicit setup, so none is.
        if (ForwardedHeaders.Any(http.Request.Headers.ContainsKey))
            return false;
        // No address means an in-process or socket transport, which only the same machine reaches.
        var remote = http.Connection.RemoteIpAddress;
        return (remote is null || IPAddress.IsLoopback(remote)) && LocalHosts.Contains(http.Request.Host.Host);
    }

    private static bool IsLocalOrigin(string origin) =>
        Uri.TryCreate(origin, UriKind.Absolute, out var uri) && LocalHosts.Contains(uri.Host);
}
