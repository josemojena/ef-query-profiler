using System.Text.Encodings.Web;
using EFQueryProfiler.Capture;
using EFQueryProfiler.Tests.Infrastructure;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Razor.TagHelpers;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;

namespace EFQueryProfiler.Tests.Api;

public sealed class ScriptTagHelperTests
{
    [Fact]
    public void A_recorded_page_gets_the_bar_under_its_path_base_and_base_path()
    {
        using var services = Services();
        using var _ = services.GetRequiredService<ProfileContext>().Enter(Recorders.Create());

        Assert.Equal("""<script src="/app/debug/sql/toolbar.js"></script>""", Render(services, "/app"));
    }

    [Fact]
    public void A_page_the_profiler_does_not_record_gets_nothing()
    {
        using var services = Services();

        Assert.Equal("", Render(services, ""));
    }

    [Fact]
    public void Without_the_profiler_services_the_layout_still_renders()
    {
        using var services = new ServiceCollection().BuildServiceProvider();

        Assert.Equal("", Render(services, ""));
    }

    private static ServiceProvider Services() => new ServiceCollection()
        .AddSingleton<IConfiguration>(new ConfigurationBuilder().Build())
        .AddSingleton<IHostEnvironment>(new HostingEnvironment { ContentRootPath = AppContext.BaseDirectory })
        .AddQueryProfiler(options => options.BasePath = "/debug/sql")
        .BuildServiceProvider();

    private static string Render(IServiceProvider services, string pathBase)
    {
        var helper = new QueryProfilerScriptTagHelper(services)
        {
            ViewContext = new ViewContext { HttpContext = new DefaultHttpContext { Request = { PathBase = pathBase } } },
        };
        var context = new TagHelperContext([], new Dictionary<object, object>(), "bar");
        var output = new TagHelperOutput("query-profiler-script", [], (_, _) =>
            Task.FromResult<TagHelperContent>(new DefaultTagHelperContent()));

        helper.Process(context, output);

        using var html = new StringWriter();
        output.WriteTo(html, HtmlEncoder.Default);
        return html.ToString();
    }
}
