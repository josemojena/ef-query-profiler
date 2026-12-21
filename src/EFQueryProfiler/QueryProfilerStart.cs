using EFQueryProfiler.Capture;
using EFQueryProfiler.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace EFQueryProfiler;

internal static class QueryProfilerStart
{
    /// <summary>Starts recording, unless outside Development or switched off.</summary>
    public static bool TryStart(IServiceProvider services)
    {
        if (services.GetService<ProfileHistory>() is null)
            throw new InvalidOperationException(
                "Unable to find the query profiler services. Call services.AddQueryProfiler() before app.UseQueryProfiler().");

        var environment = services.GetRequiredService<IHostEnvironment>();
        var configuration = services.GetRequiredService<IConfiguration>();
        if (!environment.IsDevelopment() || configuration["EF_QUERY_PROFILER_DISABLED"] == "1")
            return false;

        services.GetRequiredService<ProfileSender>().Start();
        var outside = services.GetRequiredService<OutsideProfiles>();
        outside.Start();
        services.GetRequiredService<EfCoreCommandObserver>().Start();
        services.GetRequiredService<IHostApplicationLifetime>().ApplicationStarted.Register(outside.Serve);
        return true;
    }
}
