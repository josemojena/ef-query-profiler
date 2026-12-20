using System.Security.Cryptography;
using EFQueryProfiler.Storage;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Controllers;
using Microsoft.AspNetCore.Routing;

namespace EFQueryProfiler.Capture;

internal sealed class ProfileRecorder(string method, TimeProvider time)
{
    private readonly long _startTimestamp = time.GetTimestamp();

    public string Token { get; } = Convert.ToHexStringLower(RandomNumberGenerator.GetBytes(3));
    public DateTimeOffset StartedAt { get; } = time.GetUtcNow();

    public RequestProfile Complete(HttpContext context, ProfileOutcome outcome)
    {
        var endpoint = context.GetEndpoint();
        var route = (endpoint as RouteEndpoint)?.RoutePattern.RawText;
        var action = endpoint?.Metadata.GetMetadata<ControllerActionDescriptor>();

        return new RequestProfile(
            Token,
            method,
            route is null ? null : "/" + route.TrimStart('/'),
            action is null ? null : $"{action.ControllerTypeInfo.Name}.{action.ActionName}",
            outcome == ProfileOutcome.Completed ? context.Response.StatusCode : null,
            outcome,
            StartedAt,
            time.GetElapsedTime(_startTimestamp).TotalMilliseconds);
    }
}
