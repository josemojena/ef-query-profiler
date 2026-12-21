using EFQueryProfiler.Analysis;
using EFQueryProfiler.Output;
using EFQueryProfiler.Storage;
using Microsoft.Extensions.Options;

namespace EFQueryProfiler.Capture;

/// <summary>Where every finished profile goes: its warnings, the history, the terminal and another app's panel.</summary>
internal sealed class ProfileKeeper(ProfileHistory history, ProfileTerminal terminal, ProfileSender sender, IOptions<QueryProfilerOptions> options)
{
    private readonly QueryProfilerOptions _options = options.Value;

    public Profile Keep(Profile profile)
    {
        profile = profile with { Warnings = ProfileAnalyzer.Analyze(profile, _options) };
        history.Add(profile);
        terminal.Write(profile);
        sender.Send(profile);
        return profile;
    }
}
