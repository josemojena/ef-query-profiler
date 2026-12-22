using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json.Serialization;
using EFQueryProfiler.Capture;
using EFQueryProfiler.Privacy;
using EFQueryProfiler.Storage;

namespace EFQueryProfiler.Analysis;

internal enum Severity
{
    [JsonStringEnumMemberName("problem")] Problem,
    [JsonStringEnumMemberName("warning")] Warning,
    [JsonStringEnumMemberName("info")] Info,
}

/// <summary>What a rule must see to tell: with a value hidden, it says it could not check instead of guessing.</summary>
[Flags]
internal enum Evidence
{
    Sql = 0,
    Values = 1,
    Rows = 2,
    Model = 4,
}

/// <param name="Code">The EF Core code that does it.</param>
/// <param name="Sql">The same change in SQL, as a migration would run it.</param>
/// <param name="Index">The index it adds, by name: what a trial of it asks for.</param>
/// <param name="On">The table and columns of the index it adds.</param>
internal sealed record HintFix(string Kind, string Text, string? Code = null, string? Sql = null, string? Index = null, IndexOn? On = null);

/// <param name="Columns">In order, a descending one with " DESC" and one with an operator class with it.</param>
internal sealed record IndexOn(string Table, ImmutableArray<string> Columns);

/// <summary>What a rule found in a query, in the shape the panel shows for any finding.</summary>
/// <param name="About">"query": about this statement, as every static hint is.</param>
/// <param name="Unchecked">The rule could not tell because a value was hidden; the message says what would show it.</param>
/// <param name="Step">The plan step it is about, by its place among every step, parents first.</param>
internal sealed record Finding(
    string Rule,
    Severity Severity,
    string About,
    string Message,
    string? Table = null,
    string? Column = null,
    HintFix? Fix = null,
    string? Docs = null,
    bool? Unchecked = null,
    int? Step = null);

/// <summary>What a rule's check returns; the analyzer adds the rule's id, severity and docs.</summary>
/// <param name="Severity">When this case weighs less than the rule's own severity.</param>
internal sealed record Hint(string Message, string? Table = null, string? Column = null, HintFix? Fix = null, bool Unchecked = false, Severity? Severity = null);

/// <summary>A rule about one statement, read from its SQL, its values, its rows and the EF Core model.</summary>
internal interface IQueryRule
{
    /// <summary>Stable once shipped: the panel and the docs name the rule by it.</summary>
    string Id { get; }

    /// <summary>"*" for every database, or an engine and its versions: "postgres", "postgres@18", "postgres@&lt;18".</summary>
    string Applies { get; }

    Severity Severity { get; }

    Evidence Needs { get; }

    /// <summary>Why it costs, for any query it finds.</summary>
    string Explanation { get; }

    /// <summary>The better way, as EF Core code.</summary>
    string Example { get; }

    string? Docs { get; }

    IEnumerable<Hint> Check(HintContext context);
}

internal sealed record QueryRule(
    string Id,
    string Applies,
    Severity Severity,
    Evidence Needs,
    string Explanation,
    string Example,
    string? Docs,
    Func<HintContext, IEnumerable<Hint>> Checks) : IQueryRule
{
    public IEnumerable<Hint> Check(HintContext context) => Checks(context);
}

/// <summary>One query, its SQL read, and what its model and values can say about it.</summary>
internal sealed class HintContext(QueryRecord query, SqlQuery sql)
{
    public QueryRecord Query { get; } = query;
    public SqlQuery Sql { get; } = sql;

    /// <summary>A parameter's value, when the app shows values and this one is not a secret.</summary>
    public bool TryValue(string name, out object? value)
    {
        value = null;
        for (var i = 0; i < Query.ParamNames.Length && i < Query.Params.Length; i++)
            if (Query.ParamNames[i].TrimStart('@', ':', '$') == name)
            {
                value = Query.Params[i];
                return value is not SqlPrivacy.Redacted;
            }
        return false;
    }

    /// <summary>An operand the SQL does not show: a parameter without its value, or text the privacy mode replaced.</summary>
    public bool Hidden(SqlOperand operand) => operand.Kind switch
    {
        OperandKind.Parameter => !TryValue(operand.Text, out _),
        OperandKind.Text => !Query.ValuesShown,
        _ => false,
    };

    public long? Number(SqlOperand operand) => operand.Kind switch
    {
        OperandKind.Number => long.TryParse(operand.Text, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n) ? n : null,
        OperandKind.Parameter when TryValue(operand.Text, out var value) => value switch
        {
            int or long or short or byte or uint or ushort or sbyte => Convert.ToInt64(value, CultureInfo.InvariantCulture),
            _ => null,
        },
        _ => null,
    };

    /// <summary>A text value the SQL shows: a literal without its quotes, or a parameter's string.</summary>
    public string? TextOf(SqlOperand operand) => operand.Kind switch
    {
        OperandKind.Text when Query.ValuesShown && operand.Text.Length >= 2 => operand.Text[1..^1].Replace("''", "'", StringComparison.Ordinal),
        OperandKind.Parameter when TryValue(operand.Text, out var value) => value as string,
        _ => null,
    };

    public Mapped? Table(string? name) =>
        name is not null && Query.Model is { } model ? Mapped.Find(model, name) : null;

    /// <summary>How the app's code reaches the entity's rows: db.Items, or db.Set&lt;Item&gt;().</summary>
    public string Set(Mapped mapped) => "db." + N1Advisor.SetName(Query.Context, mapped.Entity);
}

internal static class HintAnalyzer
{
    /// <summary>Each query's findings, by query id, for the queries that have any.</summary>
    public static Dictionary<string, ImmutableArray<Finding>> Findings(Profile profile)
    {
        var found = new Dictionary<string, ImmutableArray<Finding>>();
        var read = new Dictionary<string, SqlQuery?>();
        foreach (var query in profile.Queries)
        {
            if (!read.TryGetValue(query.Sql, out var sql))
                read[query.Sql] = sql = Read(query.Sql);
            if (sql is not null && Of(query, sql, HintRules.All) is { IsEmpty: false } findings)
                found[query.Id] = findings;
        }
        return found;
    }

    /// <summary>One query's findings, without the profile around it.</summary>
    public static ImmutableArray<Finding> Of(QueryRecord query) =>
        Read(query.Sql) is { } sql ? Of(query, sql, HintRules.All) : [];

    public static ImmutableArray<Finding> Of(QueryRecord query, SqlQuery sql, IEnumerable<IQueryRule> rules)
    {
        var engine = Engine(query.Provider);
        var context = new HintContext(query, sql);
        var findings = new List<Finding>();
        foreach (var rule in rules)
        {
            if (!Applies(rule.Applies, engine) || (rule.Needs.HasFlag(Evidence.Model) && query.Model is null))
                continue;
            foreach (var hint in Checked(rule, context))
            {
                var finding = new Finding(
                    rule.Id, hint.Severity ?? rule.Severity, "query", hint.Message, hint.Table, hint.Column, hint.Fix, rule.Docs, hint.Unchecked ? true : null);
                if (!findings.Any(f => f.Rule == finding.Rule && f.Message == finding.Message))
                    findings.Add(finding);
            }
        }
        return [.. findings.OrderBy(f => f.Severity)];
    }

    // A rule that trips over SQL it does not expect says nothing about that query, and the rest still run.
    private static List<Hint> Checked(IQueryRule rule, HintContext context)
    {
        try
        {
            return [.. rule.Check(context)];
        }
        catch (Exception)
        {
            return [];
        }
    }

    public static SqlQuery? Read(string sql)
    {
        // Cut SQL could end before its WHERE or LIMIT and look unfiltered, and a hidden one has nothing to read.
        if (sql == CommandText.Unavailable.Sql || sql.EndsWith('…'))
            return null;
        try
        {
            return SqlQuery.Parse(sql);
        }
        catch (Exception)
        {
            return null;
        }
    }

    public static string? Engine(string? provider) => provider switch
    {
        null => null,
        _ when provider.Contains("Npgsql", StringComparison.Ordinal) || provider.Contains("PostgreSQL", StringComparison.Ordinal) => "postgres",
        _ when provider.Contains("Sqlite", StringComparison.Ordinal) => "sqlite",
        _ when provider.Contains("SqlServer", StringComparison.Ordinal) => "sqlserver",
        _ when provider.Contains("MySql", StringComparison.OrdinalIgnoreCase) => "mysql",
        _ => null,
    };

    // The server's version is not known without asking it, so a rule for some versions waits until it is.
    private static bool Applies(string applies, string? engine) =>
        applies == "*" || (engine is not null && applies == engine);
}
