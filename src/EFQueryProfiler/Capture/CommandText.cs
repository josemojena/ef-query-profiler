using System.Collections;
using System.Collections.Immutable;
using EFQueryProfiler.Analysis;
using EFQueryProfiler.Privacy;

namespace EFQueryProfiler.Capture;

internal sealed record CommandText(string Sql, string Fingerprint, ImmutableArray<object?> Params, string? DuplicateKey)
{
    /// <summary>The names of <see cref="Params"/>, in the same order.</summary>
    public ImmutableArray<string> ParamNames { get; init; } = [];
    public bool ValuesShown { get; init; }

    /// <summary>How many items each list parameter holds, by its bare name: a size, never the items.</summary>
    public ImmutableDictionary<string, int> ListSizes { get; init; } = ImmutableDictionary<string, int>.Empty;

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
                ValuesShown = showValues,
                ListSizes = ListSizesOf(parameters),
            };
        }
        catch (Exception)
        {
            // A half-sanitized copy could leak what the rest hides: keep only the metadata.
            return Unavailable;
        }
    }

    private static ImmutableDictionary<string, int> ListSizesOf(IReadOnlyList<CommandParameter> parameters)
    {
        var sizes = ImmutableDictionary.CreateBuilder<string, int>();
        foreach (var parameter in parameters)
            if (parameter.Value is ICollection items and not byte[])
                sizes[parameter.Name.TrimStart('@', ':', '$')] = items.Count;
        return sizes.ToImmutable();
    }
}
