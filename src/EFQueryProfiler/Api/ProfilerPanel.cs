using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace EFQueryProfiler.Api;

internal static class ProfilerPanel
{
    // Built from ui/ with `npm run build`; consumers need no Node.
    private static readonly Lazy<byte[]> Script = new(() =>
    {
        using var stream = typeof(ProfilerPanel).Assembly.GetManifestResourceStream("EFQueryProfiler.ui.js")
            ?? throw new InvalidOperationException("The profiler UI is missing from the assembly.");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    });

    // The UI sets widths with style attributes; nothing runs inline.
    private const string ContentSecurityPolicy =
        "default-src 'self'; style-src 'self' 'unsafe-inline'; base-uri 'none'; form-action 'none'; frame-ancestors 'none'";

    public static void Map(IEndpointRouteBuilder endpoints, string basePath)
    {
        var panel = endpoints.MapGroup(basePath)
            .ExcludeFromDescription()
            .AddEndpointFilter<LocalOnlyFilter>();

        var page = Page(basePath);
        panel.MapGet("/", page);
        panel.MapGet("/stats", page);
        panel.MapGet("/{token:length(6)}", (string token, HttpContext http) =>
            token.All(char.IsAsciiHexDigitLower) ? page(http) : TypedResults.NotFound());
        panel.MapGet("/ui.js", (HttpContext http) =>
        {
            http.Response.Headers.XContentTypeOptions = "nosniff";
            return TypedResults.Bytes(Script.Value, "text/javascript; charset=utf-8");
        });
    }

    private static Func<HttpContext, IResult> Page(string basePath)
    {
        var html = $"""
            <!doctype html><html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1"><title>EF Query Profiler</title></head><body style="margin:0"><query-profiler-page data-base="{WebUtility.HtmlEncode(basePath)}"></query-profiler-page><script type="module" src="{WebUtility.HtmlEncode(basePath)}/ui.js"></script></body></html>
            """;
        return http =>
        {
            http.Response.Headers.ContentSecurityPolicy = ContentSecurityPolicy;
            http.Response.Headers.XContentTypeOptions = "nosniff";
            return TypedResults.Content(html, "text/html; charset=utf-8");
        };
    }
}
