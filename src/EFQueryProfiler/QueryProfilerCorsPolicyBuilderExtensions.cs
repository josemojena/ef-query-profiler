using EFQueryProfiler.Capture;
using Microsoft.AspNetCore.Cors.Infrastructure;

namespace Microsoft.Extensions.DependencyInjection;

public static class QueryProfilerCorsPolicyBuilderExtensions
{
    extension(CorsPolicyBuilder policy)
    {
        /// <summary>
        /// Lets a page on another origin hang its calls under the page that made them, and read
        /// the token of each one's profile. Harmless when the profiler is off.
        /// </summary>
        public CorsPolicyBuilder WithQueryProfilerHeaders()
        {
            // AllowAnyHeader is a list holding only "*": adding to it would allow only the headers listed.
            if (!policy.Build().AllowAnyHeader)
                policy.WithHeaders(QueryProfilerMiddleware.ParentHeader);
            return policy.WithExposedHeaders(QueryProfilerMiddleware.TokenHeader);
        }
    }
}
