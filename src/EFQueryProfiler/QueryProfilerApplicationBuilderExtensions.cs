using EFQueryProfiler.Capture;
using EFQueryProfiler.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

namespace Microsoft.AspNetCore.Builder;

public static class QueryProfilerApplicationBuilderExtensions
{
    extension(IApplicationBuilder app)
    {
        public IApplicationBuilder UseQueryProfiler()
        {
            var services = app.ApplicationServices;
            if (services.GetService<ProfileHistory>() is null)
                throw new InvalidOperationException(
                    "Unable to find the query profiler services. Call services.AddQueryProfiler() before app.UseQueryProfiler().");

            var environment = services.GetRequiredService<IHostEnvironment>();
            var configuration = services.GetRequiredService<IConfiguration>();
            if (!environment.IsDevelopment() || configuration["EF_QUERY_PROFILER_DISABLED"] == "1")
                return app;

            services.GetRequiredService<EfCoreCommandObserver>().Start();
            return app.UseMiddleware<QueryProfilerMiddleware>();
        }
    }
}
