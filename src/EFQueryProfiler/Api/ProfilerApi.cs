using System.Collections.Immutable;
using System.Reflection;
using System.Text.Json;
using EFQueryProfiler.Analysis;
using EFQueryProfiler.Capture;
using EFQueryProfiler.Storage;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace EFQueryProfiler.Api;

internal static class ProfilerApi
{
    private const int DefaultLimit = 50;
    private const int MaxLimit = 100;

    // The names the JSON gives each kind, as "background".
    private static readonly Dictionary<string, ProfileKind> Kinds =
        Enum.GetValues<ProfileKind>().ToDictionary(kind => JsonNamingPolicy.CamelCase.ConvertName(kind.ToString()));

    private static readonly string? Version =
        typeof(ProfilerApi).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;

    public static void Map(IEndpointRouteBuilder endpoints, string basePath)
    {
        var api = endpoints.MapGroup(basePath + "/api")
            .ExcludeFromDescription()
            .AddEndpointFilter<LocalOnlyFilter>();

        api.MapGet("/profiles", ListProfiles);
        api.MapGet("/profiles/{token}", GetProfile);
        api.MapGet("/profiles/{token}/fixes", GetFixes);
        api.MapGet("/profiles/{token}/findings", GetFindings);
        api.MapGet("/profiles/{token}/queries/{id}/analysis", AnalyzeAsync);
        api.MapPost("/profiles/{token}/queries/{id}/trial", TrialAsync);
        api.MapDelete("/profiles", ClearProfiles);
        if (endpoints.ServiceProvider.GetRequiredService<IOptions<QueryProfilerOptions>>().Value.ReceiverKey is not null)
            api.MapPost("/profiles", ProfileReceiver.ReceiveAsync);
        api.MapPost("/pages", OpenPageAsync);
        api.MapGet("/stream", Stream);
        api.MapGet("/stats/analysis", AnalyzeSessionAsync);
        api.MapGet("/stats", (ProfileHistory history) =>
            TypedResults.Json(ProfilerStatsBuilder.Build(history.Snapshot()), ProfileJson.Default.ProfilerStats));
        api.MapGet("/meta", (IOptions<QueryProfilerOptions> options, SourceOrigin origins) =>
            TypedResults.Json(
                new ProfilerMeta(1, Version, options.Value.BasePath, options.Value.SlowQueryMs, options.Value.NPlusOneThreshold, origins.Root, Findings: true, Analysis: true),
                ProfileJson.Default.ProfilerMeta));
    }

    private static Results<JsonHttpResult<ProfileListItem[]>, JsonHttpResult<ApiError>> ListProfiles(
        ProfileHistory history, string? url, string? route, string? kind, string? parent, int? status, int? limit)
    {
        if (limit is < 1 or > MaxLimit)
            return BadRequest($"limit must be between 1 and {MaxLimit}");
        ProfileKind? kindFilter = null;
        if (kind is not null)
        {
            if (!Kinds.TryGetValue(kind, out var named))
                return BadRequest($"kind must be one of {string.Join(", ", Kinds.Keys)}");
            kindFilter = named;
        }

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

    private static Results<JsonHttpResult<Dictionary<string, N1Fix>>, JsonHttpResult<ApiError>> GetFixes(string token, ProfileHistory history, SourceOrigin origins) =>
        history.Find(token) is { } profile
            ? TypedResults.Json(N1Advisor.Fixes(profile, origins.Root), ProfileJson.Default.DictionaryStringN1Fix)
            : TypedResults.Json(new ApiError("not_found"), ProfileJson.Default.ApiError, statusCode: StatusCodes.Status404NotFound);

    private static Results<JsonHttpResult<Dictionary<string, ImmutableArray<Finding>>>, JsonHttpResult<ApiError>> GetFindings(string token, ProfileHistory history) =>
        history.Find(token) is { } profile
            ? TypedResults.Json(HintAnalyzer.Findings(profile), ProfileJson.Default.DictionaryStringImmutableArrayFinding)
            : TypedResults.Json(new ApiError("not_found"), ProfileJson.Default.ApiError, statusCode: StatusCodes.Status404NotFound);

    // A GET that asks the database: it needs the profiler's header, which another site's page cannot send.
    private static async Task<Results<JsonHttpResult<QueryAnalysis>, JsonHttpResult<ApiError>>> AnalyzeAsync(
        string token, string id, string? measure, HttpContext http, ProfileHistory history, QueryExplainer explainer, CancellationToken cancellationToken)
    {
        if (!http.Request.Headers.ContainsKey(LocalOnlyFilter.ActionHeader))
            return TypedResults.Json(new ApiError("forbidden"), ProfileJson.Default.ApiError, statusCode: StatusCodes.Status403Forbidden);
        if (history.Find(token)?.Queries.FirstOrDefault(q => q.Id == id) is not { } query)
            return TypedResults.Json(new ApiError("not_found"), ProfileJson.Default.ApiError, statusCode: StatusCodes.Status404NotFound);
        var (analysis, refusal) = await explainer.AnalyzeAsync(query, measure == "1", cancellationToken);
        return analysis is not null
            ? TypedResults.Json(analysis, ProfileJson.Default.QueryAnalysis)
            : TypedResults.Json(new ApiError(refusal!.Error, refusal.Message), ProfileJson.Default.ApiError, statusCode: refusal.Status);
    }

    // Asks the database about every statement shape of the stored profiles; closing the request cancels it.
    private static async Task<Results<JsonHttpResult<SessionAnalysis>, JsonHttpResult<ApiError>>> AnalyzeSessionAsync(
        HttpContext http, ProfileHistory history, SessionAnalyzer analyzer, CancellationToken cancellationToken)
    {
        if (!http.Request.Headers.ContainsKey(LocalOnlyFilter.ActionHeader))
            return TypedResults.Json(new ApiError("forbidden"), ProfileJson.Default.ApiError, statusCode: StatusCodes.Status403Forbidden);
        return TypedResults.Json(await analyzer.AnalyzeAsync(history.Snapshot(), cancellationToken), ProfileJson.Default.SessionAnalysis);
    }

    // Creates an index in a transaction that is rolled back: only an index the analysis itself suggests.
    // A POST, so LocalOnlyFilter already asks for the profiler's header.
    private static async Task<Results<JsonHttpResult<IndexTrial>, JsonHttpResult<ApiError>>> TrialAsync(
        string token, string id, HttpContext http, ProfileHistory history, QueryExplainer explainer, CancellationToken cancellationToken)
    {
        if (history.Find(token)?.Queries.FirstOrDefault(q => q.Id == id) is not { } query)
            return TypedResults.Json(new ApiError("not_found"), ProfileJson.Default.ApiError, statusCode: StatusCodes.Status404NotFound);
        TrialRequest? body;
        try
        {
            body = await http.Request.ReadFromJsonAsync(ProfileJson.Default.TrialRequest, cancellationToken);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            body = null;
        }
        if (body?.Index is not { Length: > 0 } index)
            return BadRequest("the body must be JSON like {\"index\": \"IX_Users_Email\"}");
        var (trial, refusal) = await explainer.TrialAsync(query, index, cancellationToken);
        return trial is not null
            ? TypedResults.Json(trial, ProfileJson.Default.IndexTrial)
            : TypedResults.Json(new ApiError(refusal!.Error, refusal.Message), ProfileJson.Default.ApiError, statusCode: refusal.Status);
    }

    // Stopping ends the stream too: Kestrel would otherwise wait for an open panel until its shutdown timeout.
    private static Results<ServerSentEventsResult<string>, StatusCodeHttpResult> Stream(
        ProfileEvents events, ProfileLimits limits, IHostApplicationLifetime lifetime, CancellationToken cancellationToken) =>
        events.Subscribe() is { } subscription
            ? TypedResults.ServerSentEvents(ProfileStream.ReadAsync(events, subscription, limits.StreamHeartbeat, cancellationToken, lifetime.ApplicationStopping))
            : TypedResults.StatusCode(StatusCodes.Status503ServiceUnavailable);

    private const int MaxPageUrl = 2048;

    // A page the server did not render, such as a SPA's, so the calls it makes have a page to hang under.
    private static async Task<Results<JsonHttpResult<PageCreated>, JsonHttpResult<ApiError>>> OpenPageAsync(
        HttpRequest request, ProfileHistory history, TimeProvider time, CancellationToken cancellationToken)
    {
        PageRequest? page;
        try
        {
            page = await request.ReadFromJsonAsync(ProfileJson.Default.PageRequest, cancellationToken);
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException)
        {
            return BadRequest("the body must be JSON like {\"url\": \"/users\"}");
        }
        // Like a request's, the page's query string is left out.
        var url = page?.Url?.Split('?', '#')[0];
        if (url is not { Length: > 0 and <= MaxPageUrl } || url[0] != '/' || url.StartsWith("//", StringComparison.Ordinal))
            return BadRequest($"url must be a path starting with / and at most {MaxPageUrl} characters");

        var profile = new Profile
        {
            Token = ProfileRecorder.NewToken(),
            Kind = ProfileKind.Document,
            Request = new RequestInfo("GET", url, null, null),
            Outcome = ProfileOutcome.Completed,
            StartedAt = time.GetUtcNow().ToUnixTimeMilliseconds(),
            DurationMs = 0,
            Framework = new FrameworkInfo("browser", null),
            Queries = [],
            Summary = new ProfileSummary(0, 0, OperationCount: 0, ErrorCount: 0, UnrecordedQueries: null),
        };
        history.Add(profile);
        return TypedResults.Json(new PageCreated(profile.Token), ProfileJson.Default.PageCreated);
    }

    private static NoContent ClearProfiles(ProfileHistory history)
    {
        history.Clear();
        return TypedResults.NoContent();
    }

    private static JsonHttpResult<ApiError> BadRequest(string message) =>
        TypedResults.Json(new ApiError(message), ProfileJson.Default.ApiError, statusCode: StatusCodes.Status400BadRequest);
}
