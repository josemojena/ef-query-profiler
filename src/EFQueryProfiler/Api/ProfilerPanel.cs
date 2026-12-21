using System.Net;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Http.HttpResults;
using Microsoft.AspNetCore.Routing;

namespace EFQueryProfiler.Api;

internal static class ProfilerPanel
{
    // Built from ui/ with `npm run build`; consumers need no Node.
    private static readonly Lazy<byte[]> Ui = new(() => Resource("ui.js"));
    private static readonly Lazy<byte[]> Toolbar = new(() => Resource("toolbar.js"));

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
        panel.MapGet("/ui.js", (HttpContext http) => Script(http, Ui.Value));
        panel.MapGet("/toolbar.js", (HttpContext http) => Script(http, Toolbar.Value));
    }

    private static FileContentHttpResult Script(HttpContext http, byte[] script)
    {
        http.Response.Headers.XContentTypeOptions = "nosniff";
        return TypedResults.Bytes(script, "text/javascript; charset=utf-8");
    }

    private static byte[] Resource(string name)
    {
        using var stream = typeof(ProfilerPanel).Assembly.GetManifestResourceStream("EFQueryProfiler." + name)
            ?? throw new InvalidOperationException($"The profiler's {name} is missing from the assembly.");
        using var copy = new MemoryStream();
        stream.CopyTo(copy);
        return copy.ToArray();
    }

    private static Func<HttpContext, IResult> Page(string basePath) => http =>
    {
        // Behind UsePathBase the browser sees the app under a prefix that routing has removed.
        var at = WebUtility.HtmlEncode(http.Request.PathBase + basePath);
        var html = $"""
            <!doctype html><html lang="en"><head><meta charset="utf-8"><meta name="viewport" content="width=device-width, initial-scale=1"><title>EF Query Profiler</title></head><body style="margin:0"><query-profiler-page data-base="{at}"></query-profiler-page><script type="module" src="{at}/ui.js"></script></body></html>
            """;
        http.Response.Headers.ContentSecurityPolicy = ContentSecurityPolicy;
        http.Response.Headers.XContentTypeOptions = "nosniff";
        return TypedResults.Content(html, "text/html; charset=utf-8");
    };
}
