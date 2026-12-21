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
        var request = http.Request;
        http.Response.Headers.CacheControl = "no-store";

        if (!IsLocal(http))
            return ValueTask.FromResult<object?>(TypedResults.NotFound());
        if (request.Headers.Origin is [{ } origin] && !IsLocalOrigin(origin))
            return ValueTask.FromResult<object?>(TypedResults.StatusCode(StatusCodes.Status403Forbidden));
        // A page on another site can't send a custom header without a preflight, which nothing here answers.
        if (!HttpMethods.IsGet(request.Method) && !request.Headers.ContainsKey(ActionHeader))
            return ValueTask.FromResult<object?>(TypedResults.StatusCode(StatusCodes.Status403Forbidden));

        return next(invocation);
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
