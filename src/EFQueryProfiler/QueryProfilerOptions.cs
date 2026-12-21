using System.ComponentModel.DataAnnotations;
using Microsoft.Extensions.Options;

namespace EFQueryProfiler;

public sealed class QueryProfilerOptions
{
    public string BasePath { get; set; } = "/_profiler";

    [Range(0.001, double.MaxValue)]
    public double SlowQueryMs { get; set; } = 100;

    [Range(2, int.MaxValue)]
    public int NPlusOneThreshold { get; set; } = 5;

    public bool Log { get; set; }

    internal TextWriter Output { get; set; } = Console.Out;
}

[OptionsValidator]
internal sealed partial class QueryProfilerOptionsValidator : IValidateOptions<QueryProfilerOptions>;
