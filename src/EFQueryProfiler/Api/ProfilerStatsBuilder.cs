using System.Collections.Immutable;
using System.Text.Json;
using EFQueryProfiler.Storage;

namespace EFQueryProfiler.Api;

internal static class ProfilerStatsBuilder
{
    private const int Top = 10;

    public static ProfilerStats Build(IReadOnlyList<Profile> profiles)
    {
        var statements = profiles
            .SelectMany(profile => profile.Queries.Select(query => (profile.Token, Query: query)))
            .GroupBy(entry => entry.Query.Fingerprint)
            .Select(group =>
            {
                var slowest = group.MaxBy(entry => entry.Query.DurationMs ?? 0);
                return new StatementStat(
                    group.Key,
                    slowest.Query.Sql,
                    group.Count(),
                    Round(group.Sum(entry => entry.Query.DurationMs ?? 0)),
                    slowest.Query.DurationMs ?? 0,
                    slowest.Token);
            })
            .ToList();

        var routes = profiles
            .GroupBy(profile => profile.Request.Url)
            .Select(group => new RouteStat(
                group.Key,
                group.Count(),
                group.Sum(p => p.Summary.QueryCount),
                Round(group.Sum(p => p.Summary.DbTimeMs)),
                group.Sum(p => p.Warnings.Length)))
            .OrderByDescending(route => route.DbTimeMs);

        return new ProfilerStats(
            profiles.Count,
            profiles.GroupBy(p => JsonNamingPolicy.CamelCase.ConvertName(p.Kind.ToString()))
                .ToImmutableDictionary(group => group.Key, group => group.Count()),
            [.. statements.OrderByDescending(s => s.MaxMs).Take(Top)],
            [.. statements.OrderByDescending(s => s.Count).Take(Top)],
            [],
            [.. routes]);
    }

    private static double Round(double ms) => Math.Round(ms, 2);
}
