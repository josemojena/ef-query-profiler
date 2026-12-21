using EFQueryProfiler;
using EFQueryProfiler.Capture;
using EFQueryProfiler.Storage;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Microsoft.Extensions.DependencyInjection;

public static class QueryProfilerServiceCollectionExtensions
{
    extension(IServiceCollection services)
    {
        public IServiceCollection AddQueryProfiler(Action<QueryProfilerOptions>? configure = null)
        {
            services.AddOptions<QueryProfilerOptions>().Configure(configure ?? (_ => { }));
            services.TryAddSingleton(TimeProvider.System);
            services.TryAddSingleton(new ProfileLimits());
            services.TryAddSingleton<ProfileHistory>();
            services.TryAddSingleton<ProfileContext>();
            services.TryAddSingleton<EfCoreCommandObserver>();
            return services;
        }
    }
}
