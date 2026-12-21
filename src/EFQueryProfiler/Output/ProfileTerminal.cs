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
        if (!_options.Log)
            return;

        var lines = TerminalFormat.Warnings(profile, origins.Root).Select(line => "  " + line).Prepend(TerminalFormat.Profile(profile));
        // One write per profile, so concurrent requests never interleave their lines.
        _options.Output.Write(string.Join(Environment.NewLine, lines) + Environment.NewLine);
    }
}
