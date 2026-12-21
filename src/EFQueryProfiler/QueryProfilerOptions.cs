using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;

namespace EFQueryProfiler;

/// <summary>Settings for <c>AddQueryProfiler(options => ...)</c>.</summary>
public sealed class QueryProfilerOptions
{
    /// <summary>Where the panel and its API live, as in the default <c>/_profiler</c>.</summary>
    [RegularExpression("^(/[A-Za-z0-9._~-]+)+$", ErrorMessage = "BasePath must start with / and not end with one, as in /_profiler.")]
    public string BasePath { get; set; } = "/_profiler";

    /// <summary>A query that takes longer than this, in milliseconds, is slow.</summary>
    [Range(0.001, double.MaxValue)]
    public double SlowQueryMs { get; set; } = 100;

    /// <summary>How many times a request must run the same statement for it to be an N+1.</summary>
    [Range(2, int.MaxValue)]
    public int NPlusOneThreshold { get; set; } = 5;

    /// <summary>Writes a line per request to the terminal. Also on with <c>EF_QUERY_PROFILER_LOG=1</c>.</summary>
    public bool Log { get; set; }

    /// <summary>
    /// Finds the line of the app's code that ran each query, from the stack, if the app was built
    /// with symbols. About 40 µs a query. A query tagged with TagWithCallSite() has its line anyway.
    /// </summary>
    public bool CaptureOrigin { get; set; } = true;

    /// <summary>
    /// Lets the panel measure a recorded read: it runs it again with EXPLAIN ANALYZE, inside a
    /// read-only transaction that is rolled back. The query still runs, reads its rows and takes
    /// time and locks, so turn this on only against a database you can throw away, such as a
    /// container with test data. Off by default.
    /// </summary>
    public bool MeasurePlans { get; set; }

    /// <summary>
    /// Lets another process of yours, such as a worker or a console app, show its profiles in this
    /// app's panel: it sends them with this key, from this machine. Also set with
    /// <c>EF_QUERY_PROFILER_RECEIVER_KEY</c>. Without a key the panel takes none.
    /// </summary>
    [MinLength(16, ErrorMessage = "ReceiverKey must be at least 16 characters.")]
    public string? ReceiverKey { get; set; }

    /// <summary>
    /// Sends this process's profiles, with <see cref="ReceiverKey"/>, to the panel of an app on this
    /// machine, as in <c>http://localhost:5080/_profiler</c>. Also set with
    /// <c>EF_QUERY_PROFILER_SEND_TO</c>. A panel that is not there never holds up the work.
    /// </summary>
    [RegularExpression(@"^https?://(localhost|127\.0\.0\.1|\[::1\])(:\d+)?(/[A-Za-z0-9._~-]+)*$",
        ErrorMessage = "SendTo must be the panel of an app on this machine, as in http://localhost:5080/_profiler.")]
    public string? SendTo { get; set; }

    internal TextWriter Output { get; set; } = Console.Out;

    internal HttpMessageHandler? SendHandler { get; set; }
}

[OptionsValidator]
internal sealed partial class QueryProfilerOptionsValidator : IValidateOptions<QueryProfilerOptions>;
