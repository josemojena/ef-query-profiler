using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;

namespace EFQueryProfiler;

public sealed class QueryProfilerOptions
{
    [RegularExpression("^(/[A-Za-z0-9._~-]+)+$", ErrorMessage = "BasePath must start with / and not end with one, as in /_profiler.")]
    public string BasePath { get; set; } = "/_profiler";

    [Range(0.001, double.MaxValue)]
    public double SlowQueryMs { get; set; } = 100;

    [Range(2, int.MaxValue)]
    public int NPlusOneThreshold { get; set; } = 5;

    public bool Log { get; set; }

    /// <summary>
    /// Finds the line of the app's code that ran each query, from the stack, if the app was built
    /// with symbols. About 40 µs a query. A query tagged with TagWithCallSite() has its line anyway.
    /// </summary>
    public bool CaptureOrigin { get; set; } = true;

    internal TextWriter Output { get; set; } = Console.Out;
}

[OptionsValidator]
internal sealed partial class QueryProfilerOptionsValidator : IValidateOptions<QueryProfilerOptions>;
