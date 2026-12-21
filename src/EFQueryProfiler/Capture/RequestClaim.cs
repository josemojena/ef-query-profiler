using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;

namespace EFQueryProfiler.Capture;

/// <summary>
/// Marks every request from the pipeline's first middleware on. A middleware before
/// UseQueryProfiler(), such as authentication, queries inside a request: not between requests.
/// </summary>
internal sealed class RequestClaim(EfCoreCommandObserver observer, ProfileContext profiles) : IStartupFilter
{
    public Action<IApplicationBuilder> Configure(Action<IApplicationBuilder> next) => app =>
    {
        // Asked per request: with a Startup class, UseQueryProfiler() runs after this, inside next.
        app.Use(async (context, nextMiddleware) =>
        {
            if (!observer.Started)
            {
                await nextMiddleware(context);
                return;
            }
            using (profiles.Enter(null))
                await nextMiddleware(context);
        });
        next(app);
    };
}
