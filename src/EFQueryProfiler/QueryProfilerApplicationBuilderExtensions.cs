using EFQueryProfiler;
using EFQueryProfiler.Api;
using EFQueryProfiler.Capture;
using EFQueryProfiler.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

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

            if (app is not IEndpointRouteBuilder endpoints)
                throw new InvalidOperationException(
                    "app.UseQueryProfiler() needs the WebApplication from WebApplication.CreateBuilder(args).Build().");

            services.GetRequiredService<EfCoreCommandObserver>().Start();
            ProfilerApi.Map(endpoints, services.GetRequiredService<IOptions<QueryProfilerOptions>>().Value.BasePath);
            return app.UseMiddleware<QueryProfilerMiddleware>();
        }
    }
}
