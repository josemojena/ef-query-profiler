using EFQueryProfiler.Capture;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace EFQueryProfiler;

/// <summary>
/// <c>&lt;query-profiler-script /&gt;</c> in a layout becomes the profiler's bar while the profiler
/// records the page, and nothing at all otherwise: outside Development, when switched off, or
/// without UseQueryProfiler(). Needs <c>@addTagHelper *, EFQueryProfiler</c>.
/// </summary>
[HtmlTargetElement("query-profiler-script", TagStructure = TagStructure.WithoutEndTag)]
public sealed class QueryProfilerScriptTagHelper(IServiceProvider services) : TagHelper
{
    /// <summary>Set by Razor.</summary>
    [ViewContext]
    [HtmlAttributeNotBound]
    public ViewContext ViewContext { get; set; } = null!;

    /// <inheritdoc />
    public override void Process(TagHelperContext context, TagHelperOutput output)
    {
        // Resolved here, not in the constructor, so a layout keeps working when AddQueryProfiler() is not called.
        if (services.GetService<ProfileContext>()?.Current is null)
        {
            output.SuppressOutput();
            return;
        }

        var basePath = services.GetRequiredService<IOptions<QueryProfilerOptions>>().Value.BasePath;
        output.TagName = "script";
        output.TagMode = TagMode.StartTagAndEndTag;
        output.Attributes.SetAttribute("src", $"{ViewContext.HttpContext.Request.PathBase}{basePath}/toolbar.js");
    }
}
