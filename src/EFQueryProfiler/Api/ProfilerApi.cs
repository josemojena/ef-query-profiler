using System.Reflection;
using EFQueryProfiler.Capture;
using EFQueryProfiler.Storage;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Options;

namespace EFQueryProfiler.Api;

internal static class ProfilerApi
{
    private const int DefaultLimit = 50;
    private const int MaxLimit = 100;

    private static readonly string? Version =
        typeof(ProfilerApi).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;

    public static void Map(IEndpointRouteBuilder endpoints, string basePath)
    {
        var api = endpoints.MapGroup(basePath + "/api")
            .ExcludeFromDescription()
            .AddEndpointFilter<LocalOnlyFilter>();

        api.MapGet("/profiles", ListProfiles);
        api.MapGet("/profiles/{token}", GetProfile);
        api.MapDelete("/profiles", ClearProfiles);
        api.MapGet("/stream", Stream);
        api.MapGet("/stats", (ProfileHistory history) =>
            TypedResults.Json(ProfilerStatsBuilder.Build(history.Snapshot()), ProfileJson.Default.ProfilerStats));
        api.MapGet("/meta", (IOptions<QueryProfilerOptions> options) =>
            TypedResults.Json(
                new ProfilerMeta(1, Version, options.Value.BasePath, options.Value.SlowQueryMs, options.Value.NPlusOneThreshold),
                ProfileJson.Default.ProfilerMeta));
    }

    private static Results<JsonHttpResult<ProfileListItem[]>, JsonHttpResult<ApiError>> ListProfiles(
        ProfileHistory history, string? url, string? route, string? kind, string? parent, int? status, int? limit)
    {
        if (limit is < 1 or > MaxLimit)
            return BadRequest($"limit must be between 1 and {MaxLimit}");
        if (kind is not (null or "document" or "api"))
            return BadRequest("kind must be document or api");
        ProfileKind? kindFilter = kind switch
        {
            "document" => ProfileKind.Document,
            "api" => ProfileKind.Api,
            _ => null,
        };

        var items = history.Snapshot()
            .Where(p => (url is null || p.Request.Url == url)
                && (route is null || p.Request.Route == route)
                && (kindFilter is null || p.Kind == kindFilter)
                && (parent is null || p.ParentToken == parent)
                && (status is null || p.Response?.Status == status))
            .Take(limit ?? DefaultLimit)
            .Select(ProfileListItem.From)
            .ToArray();
        return TypedResults.Json(items, ProfileJson.Default.ProfileListItemArray);
    }

    private static Results<JsonHttpResult<Profile>, Accepted, JsonHttpResult<ApiError>> GetProfile(
        string token, ProfileHistory history, ActiveProfiles active)
    {
        if (history.Find(token) is { } profile)
            return TypedResults.Json(profile, ProfileJson.Default.Profile);
        if (active.Contains(token))
            return TypedResults.Accepted((string?)null);
        return TypedResults.Json(new ApiError("not_found"), ProfileJson.Default.ApiError, statusCode: StatusCodes.Status404NotFound);
    }

    private static Results<ServerSentEventsResult<string>, StatusCodeHttpResult> Stream(
        ProfileEvents events, ProfileLimits limits, CancellationToken cancellationToken) =>
        events.Subscribe() is { } subscription
            ? TypedResults.ServerSentEvents(ProfileStream.ReadAsync(events, subscription, limits.StreamHeartbeat, cancellationToken))
            : TypedResults.StatusCode(StatusCodes.Status503ServiceUnavailable);

    private static NoContent ClearProfiles(ProfileHistory history)
    {
        history.Clear();
        return TypedResults.NoContent();
    }

    private static JsonHttpResult<ApiError> BadRequest(string message) =>
        TypedResults.Json(new ApiError(message), ProfileJson.Default.ApiError, statusCode: StatusCodes.Status400BadRequest);
}
