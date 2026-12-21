using EFQueryProfiler;
using EFQueryProfiler.Api;
using EFQueryProfiler.Capture;
using EFQueryProfiler.Output;
using EFQueryProfiler.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.AspNetCore.Hosting.Server;
using Microsoft.AspNetCore.Hosting.Server.Features;
using Microsoft.AspNetCore.Routing;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Microsoft.AspNetCore.Builder;

/// <summary>Turns the query profiler on.</summary>
public static class QueryProfilerApplicationBuilderExtensions
{
    extension(IApplicationBuilder app)
    {
        /// <summary>
        /// Records what EF Core does for each request, and serves the panel at <c>/_profiler</c>.
        /// Does nothing outside Development or with <c>EF_QUERY_PROFILER_DISABLED=1</c>. Call it
        /// right after Build(), before code that queries at startup, such as migrations, and
        /// before UseCors() and the middleware whose queries it should see.
        /// </summary>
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
            var basePath = services.GetRequiredService<IOptions<QueryProfilerOptions>>().Value.BasePath;
            ProfilerApi.Map(endpoints, basePath);
            ProfilerPanel.Map(endpoints, basePath);
            // The addresses are known only once the server listens.
            services.GetRequiredService<IHostApplicationLifetime>().ApplicationStarted.Register(() =>
                services.GetRequiredService<ProfileTerminal>().WritePanel(
                    services.GetRequiredService<IServer>().Features.Get<IServerAddressesFeature>()?.Addresses ?? []));
            return app.UseMiddleware<QueryProfilerMiddleware>();
        }
    }
}
