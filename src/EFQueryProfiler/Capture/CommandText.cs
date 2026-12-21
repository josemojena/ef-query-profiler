using System.Collections.Immutable;
using EFQueryProfiler.Analysis;
using EFQueryProfiler.Privacy;

namespace EFQueryProfiler.Capture;

internal sealed record CommandText(string Sql, string Fingerprint, ImmutableArray<object?> Params, string? DuplicateKey)
{
    /// <summary>The names of <see cref="Params"/>, in the same order.</summary>
    public ImmutableArray<string> ParamNames { get; init; } = [];

    public static readonly CommandText Unavailable = new("[not shown]", "", [], null);

    public static CommandText Capture(
        string sql, string loggedSql, IReadOnlyList<CommandParameter> parameters, bool showValues, int maxSqlLength)
    {
        try
        {
            var shown = showValues ? loggedSql : SqlPrivacy.HideTextAndComments(loggedSql);
            return new CommandText(
                shown.Length > maxSqlLength ? shown[..maxSqlLength] + "…" : shown,
                SqlShape.Fingerprint(sql),
                showValues ? SqlPrivacy.ShowValues(sql, parameters) : [],
                Privacy.DuplicateKey.Compute(sql, parameters))
            {
                ParamNames = showValues ? [.. parameters.Select(p => p.Name)] : [],
            };
        }
        catch (Exception)
        {
            // A half-sanitized copy could leak what the rest hides: keep only the metadata.
            return Unavailable;
        }
    }
}
