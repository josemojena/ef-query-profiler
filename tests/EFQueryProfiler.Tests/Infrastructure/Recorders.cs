using EFQueryProfiler.Capture;
using EFQueryProfiler.Storage;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace EFQueryProfiler.Tests.Infrastructure;

internal static class Recorders
{
    public static ProfileRecorder Create(ProfileLimits? limits = null, TimeProvider? time = null) =>
        new(ProfileKind.Api, "GET", "/", limits ?? new ProfileLimits(), time ?? TimeProvider.System);

    extension(ProfileRecorder recorder)
    {
        public void Begin(Guid id, string sql, Guid connection = default, CallSite? site = null) =>
            recorder.BeginCommand(
                id,
                CommandText.Capture(sql, sql, [], showValues: false, maxSqlLength: 10_000),
                DbCommandMethod.ExecuteReader,
                CommandSource.LinqQuery,
                connection,
                site);
    }
}
