using EFQueryProfiler.Capture;
using EFQueryProfiler.Storage;

namespace EFQueryProfiler.Tests.Infrastructure;

internal static class Recorders
{
    public static ProfileRecorder Create(ProfileLimits? limits = null, TimeProvider? time = null) =>
        new(ProfileKind.Api, "GET", "/", limits ?? new ProfileLimits(), time ?? TimeProvider.System);
}
