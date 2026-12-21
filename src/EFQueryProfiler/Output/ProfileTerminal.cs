using EFQueryProfiler.Capture;
using EFQueryProfiler.Storage;
using Microsoft.Extensions.Options;

namespace EFQueryProfiler.Output;

internal sealed class ProfileTerminal(IOptions<QueryProfilerOptions> options, SourceOrigin origins)
{
    private readonly QueryProfilerOptions _options = options.Value;

    public void WritePanel(IEnumerable<string> serverAddresses)
    {
        foreach (var line in TerminalFormat.Panel(serverAddresses, _options.BasePath))
            _options.Output.WriteLine(line);
    }

    public void Write(Profile profile)
    {
        if (_options.Log)
            WriteRun(profile);
    }

    /// <summary>A script's run, printed as it ends whatever <see cref="QueryProfilerOptions.Log"/> says: there is no panel to see it in.</summary>
    public void WriteRun(Profile profile, string? footer = null)
    {
        var lines = TerminalFormat.Warnings(profile, origins.Root)
            .Append(footer)
            .OfType<string>()
            .Select(line => "  " + line)
            .Prepend(TerminalFormat.Profile(profile));
        // One write per profile, so concurrent requests never interleave their lines.
        _options.Output.Write(string.Join(Environment.NewLine, lines) + Environment.NewLine);
    }
}
