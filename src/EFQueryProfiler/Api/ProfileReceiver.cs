using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using EFQueryProfiler.Output;
using EFQueryProfiler.Storage;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.Extensions.Options;

namespace EFQueryProfiler.Api;

/// <summary>Takes the profiles another process of this machine sends, with the panel's key.</summary>
internal static class ProfileReceiver
{
    public const string KeyHeader = "X-Query-Profiler-Key";
    private const int UrlLength = 2_048;

    public static async Task<Results<NoContent, JsonHttpResult<ApiError>>> ReceiveAsync(
        HttpContext http, ProfileHistory history, ProfileTerminal terminal, ProfileLimits limits, IOptions<QueryProfilerOptions> options, CancellationToken cancellationToken)
    {
        var request = http.Request;
        // A page always says where it comes from; only a process sends none.
        if (request.Headers.Origin.Count > 0)
            return Error(StatusCodes.Status403Forbidden, "forbidden");
        if (!KeyMatches(request.Headers[KeyHeader], options.Value.ReceiverKey!))
            return Error(StatusCodes.Status401Unauthorized, "unauthorized");
        if (!request.HasJsonContentType())
            return Error(StatusCodes.Status415UnsupportedMediaType, "unsupported_media_type");
        if (request.ContentLength is not { } length)
            return Error(StatusCodes.Status411LengthRequired, "length_required");
        if (length > limits.UploadBytes)
            return Error(StatusCodes.Status413PayloadTooLarge, "too_large");
        if (http.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } bodySize)
            bodySize.MaxRequestBodySize = limits.UploadBytes;

        ProfileUpload? upload;
        try
        {
            upload = await request.ReadFromJsonAsync(ProfileJson.Default.ProfileUpload, cancellationToken);
        }
        catch (JsonException)
        {
            return Error(StatusCodes.Status400BadRequest, "bad_request", "The body is not a profile.");
        }
        if (upload is null)
            return Error(StatusCodes.Status400BadRequest, "bad_request", "The body is not a profile.");
        if (upload.SchemaVersion != ProfileUpload.CurrentSchema)
            return Error(StatusCodes.Status400BadRequest, "unsupported_schema", $"This panel reads schema {ProfileUpload.CurrentSchema}.");
        if (Invalid(upload, limits) is { } reason)
            return Error(StatusCodes.Status400BadRequest, "bad_request", reason);

        // Its queries ran on a connection of the other process, which this one cannot ask.
        var profile = upload.Profile with
        {
            Received = true,
            Queries = [.. upload.Profile.Queries.Select(query => query with { Database = null })],
        };
        if (history.Receive(profile, upload.Revision) && profile.Outcome != ProfileOutcome.Running)
            terminal.Write(profile);
        return TypedResults.NoContent();
    }

    private static bool KeyMatches(string? sent, string key) =>
        sent is not null && CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(sent), Encoding.UTF8.GetBytes(key));

    private static string? Invalid(ProfileUpload upload, ProfileLimits limits)
    {
        var profile = upload.Profile;
        if (upload.Revision < 1)
            return "The revision starts at 1.";
        if (profile.Token is not { Length: 6 } token || !token.All(char.IsAsciiHexDigitLower))
            return "The token is six lowercase hex digits.";
        if (profile.Request is null || profile.Request.Url.Length > UrlLength)
            return "The request is missing or too long.";
        if (profile.Queries.Length > limits.QueriesPerProfile)
            return $"A profile holds at most {limits.QueriesPerProfile} queries.";
        // The sender cuts the SQL it records at the same length, and marks the cut with one character.
        if (profile.Queries.Any(query => query.Sql.Length > limits.SqlLength + 1))
            return $"A query's SQL is at most {limits.SqlLength} characters.";
        return null;
    }

    private static JsonHttpResult<ApiError> Error(int status, string error, string? message = null) =>
        TypedResults.Json(new ApiError(error, message), ProfileJson.Default.ApiError, statusCode: status);
}
