using EFQueryProfiler;

namespace Microsoft.Extensions.Hosting;

/// <summary>Turns the query profiler on in an app without requests: a console app or a worker.</summary>
public static class QueryProfilerHostExtensions
{
    extension(IHost host)
    {
        /// <summary>
        /// Records what EF Core does outside requests: until the host runs, everything as one
        /// profile, printed in the terminal at the end if it never runs; then each
        /// <c>ProfileTaskAsync()</c>, and the queries between them. Does nothing outside Development
        /// or with <c>EF_QUERY_PROFILER_DISABLED=1</c>. Call it right after Build().
        /// </summary>
        public IHost UseQueryProfiler()
        {
            QueryProfilerStart.TryStart(host.Services);
            return host;
        }
    }
}
