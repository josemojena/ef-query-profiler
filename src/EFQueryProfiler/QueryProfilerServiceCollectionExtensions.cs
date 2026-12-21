using EFQueryProfiler;
using EFQueryProfiler.Analysis;
using EFQueryProfiler.Capture;
using EFQueryProfiler.Output;
using EFQueryProfiler.Storage;
using Microsoft.AspNetCore.Hosting;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Options;

namespace Microsoft.Extensions.DependencyInjection;

/// <summary>Registers the query profiler.</summary>
public static class QueryProfilerServiceCollectionExtensions
{
    extension(IServiceCollection services)
    {
        /// <summary>
        /// Adds the profiler's services. Nothing is recorded until <c>app.UseQueryProfiler()</c>, or
        /// <c>host.UseQueryProfiler()</c> in a console app, and then only in Development. The options
        /// are checked when the app starts.
        /// </summary>
        public IServiceCollection AddQueryProfiler(Action<QueryProfilerOptions>? configure = null)
        {
            services.AddOptions<QueryProfilerOptions>()
                .Configure(configure ?? (_ => { }))
                .Configure<IConfiguration>((options, configuration) =>
                {
                    options.Log |= configuration["EF_QUERY_PROFILER_LOG"] == "1";
                    options.ReceiverKey ??= configuration["EF_QUERY_PROFILER_RECEIVER_KEY"];
                    options.SendTo ??= configuration["EF_QUERY_PROFILER_SEND_TO"];
                })
                .ValidateOnStart();
            services.TryAddEnumerable(
                ServiceDescriptor.Singleton<IValidateOptions<QueryProfilerOptions>, QueryProfilerOptionsValidator>());
            services.TryAddSingleton(TimeProvider.System);
            services.TryAddSingleton(new ProfileLimits());
            services.TryAddSingleton<ProfileEvents>();
            services.TryAddSingleton<ProfileHistory>();
            services.TryAddSingleton<ProfileContext>();
            services.TryAddSingleton<ActiveProfiles>();
            services.TryAddSingleton(provider => new SourceOrigin(
                SourceOrigin.FindRoot(provider.GetRequiredService<IHostEnvironment>().ContentRootPath),
                provider.GetRequiredService<IOptions<QueryProfilerOptions>>().Value.CaptureOrigin));
            services.TryAddSingleton<EfCoreCommandObserver>();
            services.TryAddSingleton<ProfileTerminal>();
            services.TryAddSingleton<ProfileSender>();
            services.TryAddSingleton<ProfileKeeper>();
            services.TryAddSingleton<OutsideProfiles>();
            services.TryAddSingleton<ProfileTasks>();
            services.TryAddEnumerable(ServiceDescriptor.Transient<IStartupFilter, RequestClaim>());
            services.TryAddSingleton<QueryExplainer>();
            services.TryAddSingleton<SessionAnalyzer>();
            return services;
        }
    }
}
