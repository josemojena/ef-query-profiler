using EFQueryProfiler.Capture;
using EFQueryProfiler.Storage;
using Microsoft.Extensions.DependencyInjection;

namespace EFQueryProfiler.Testing;

/// <summary>Lets a test check the queries a request ran.</summary>
public static class QueryProfilerTestingExtensions
{
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    extension(IServiceProvider services)
    {
        /// <summary>
        /// The queries of the request that answered <paramref name="response"/>, and only its own, however
        /// many tests share the app. Call it on the services of the app under test, as in
        /// <c>factory.Services.QueriesOfAsync(response)</c>. It throws if the profiler did not record the
        /// request, so a test never passes because nothing was watching.
        /// </summary>
        /// <exception cref="InvalidOperationException">The profiler did not record the request.</exception>
        public async Task<RecordedQueries> QueriesOfAsync(HttpResponseMessage response, CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(response);
            if (!response.Headers.TryGetValues(QueryProfilerMiddleware.TokenHeader, out var tokens) || tokens.FirstOrDefault() is not { } token)
                throw new InvalidOperationException(
                    $"The response has no {QueryProfilerMiddleware.TokenHeader} header: the profiler did not record its request. "
                    + "The app under test must call AddQueryProfiler() and UseQueryProfiler(), and run in the Development environment, as WebApplicationFactory does by default.");
            if (services.GetService<ProfileHistory>() is not { } history)
                throw new InvalidOperationException("These services have no query profiler. Use the Services of the app that answered.");

            var active = services.GetRequiredService<ActiveProfiles>();
            using var patience = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            patience.CancelAfter(Patience);
            while (true)
            {
                // Asked first: a request is kept before it stops being active.
                var running = active.Contains(token);
                if (history.Find(token) is { } profile)
                    return new RecordedQueries(profile, services.GetRequiredService<SourceOrigin>().Root);
                if (!running)
                    throw new InvalidOperationException(
                        $"This app has no record of request {token}. Another app answered it, as when WithWebHostBuilder() makes a second one, its history was cleared, or over 100 requests came after it.");
                try
                {
                    await Task.Delay(10, patience.Token);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    throw new InvalidOperationException($"Request {token} is still running. Read its response to the end before asking for its queries.");
                }
            }
        }
    }
}
