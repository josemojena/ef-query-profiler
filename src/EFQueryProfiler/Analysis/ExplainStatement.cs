using System.Collections.Immutable;
using System.Globalization;
using System.Text;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using EFQueryProfiler.Capture;
using EFQueryProfiler.Privacy;
using EFQueryProfiler.Storage;

namespace EFQueryProfiler.Analysis;

internal enum NoPlanProblem
{
    [JsonStringEnumMemberName("not_explainable")] NotExplainable,
    [JsonStringEnumMemberName("not_measurable")] NotMeasurable,
}

/// <summary>Why a query has no plan, in words for the person looking at it.</summary>
internal sealed record NoPlan(NoPlanProblem Problem, string Message);

/// <param name="Sql">The statement to put after EXPLAIN: the recorded one, with its values written in or numbered.</param>
/// <param name="Unbound">How many numbered parameters a generic plan leaves without a value.</param>
/// <param name="Generic">Planned for any values, from the statement prepared with $1, $2…</param>
internal sealed record ExplainRequest(string Sql, int Unbound, bool Generic, bool Approximate);

/// <summary>
/// What to ask PostgreSQL for a recorded query. With its values shown and whole, they are written
/// into the SQL as literals, which PostgreSQL types by what they are compared with, so the plan is
/// the one the app got. Hidden or cut, the statement is prepared with numbered parameters and
/// planned for any values (plan_cache_mode = force_generic_plan, from PostgreSQL 12).
/// </summary>
internal static partial class ExplainStatement
{
    public static readonly Version GenericPlans = new(12, 0);

    private static readonly HashSet<string> Reads = new(["SELECT", "WITH", "VALUES", "TABLE"], StringComparer.OrdinalIgnoreCase);
    private static readonly HashSet<string> Writes = new(["INSERT", "UPDATE", "DELETE", "MERGE"], StringComparer.OrdinalIgnoreCase);

    public static Choice Build(QueryRecord query, Version server)
    {
        if (query.Sql == CommandText.Unavailable.Sql || query.Sql.EndsWith('…'))
            return new NoPlan(NoPlanProblem.NotExplainable, "Only part of its SQL was recorded, so the database cannot plan it as the app sent it.");
        var tokens = SqlTokenizer.Tokenize(query.Sql);
        var statements = Statements(tokens);
        if (statements > 1)
            return new NoPlan(NoPlanProblem.NotExplainable, $"This command sends {statements} statements together, as SaveChanges does: EXPLAIN plans one at a time.");
        if (FirstWord(tokens) is not { } word || !(Reads.Contains(word) || Writes.Contains(word)))
            return new NoPlan(NoPlanProblem.NotExplainable, "Only reads and writes have a plan: SELECT, INSERT, UPDATE and DELETE.");

        var names = tokens.Where(t => t.Kind == SqlTokenKind.Parameter).Select(t => Bare(t.Value)).Distinct().ToList();
        var values = names.ToDictionary(name => name, name => Value(query, name));
        // Without values, the text the SQL itself holds was replaced by '?' when recorded.
        var hiddenText = !query.ValuesShown && tokens.Any(t => t.Kind == SqlTokenKind.Text);
        if (names.Count == 0)
            return new ExplainRequest(Rewrite(tokens, _ => ""), 0, Generic: false, Approximate: hiddenText);
        var whole = query.ValuesShown && values.Values.All(v => v.Found && Whole(v.Value, query.ListSizes, v.Name));
        if (whole)
            return new ExplainRequest(Rewrite(tokens, name => Literal(values[name].Value)), 0, Generic: false, Approximate: false);
        if (server >= GenericPlans)
            return new ExplainRequest(Rewrite(tokens, name => "$" + (names.IndexOf(name) + 1)), names.Count, Generic: true, Approximate: hiddenText);
        if (query.ValuesShown && values.Values.All(v => v.Found))
            return new ExplainRequest(Rewrite(tokens, name => Literal(values[name].Value)), 0, Generic: false, Approximate: true);
        return new NoPlan(
            NoPlanProblem.NotExplainable,
            $"Its parameters' values are hidden, and PostgreSQL {server.Major} cannot plan without them: PostgreSQL 12 and later can, and EnableSensitiveDataLogging() shows the values.");
    }

    /// <summary>A read or a write: a statement with a plan, unlike BEGIN, SAVEPOINT or SET.</summary>
    public static bool IsStatement(string sql) =>
        FirstWord(SqlTokenizer.Tokenize(sql)) is { } word && (Reads.Contains(word) || Writes.Contains(word));

    /// <summary>
    /// What to run with EXPLAIN ANALYZE: a read with the values the app sent. A write would change
    /// the data, a locking read would hold its rows, and stand-ins for hidden values measure another query.
    /// </summary>
    public static Choice Measure(QueryRecord query, Version server)
    {
        var choice = Build(query, server);
        if (choice.Request is not { } request)
            return choice;
        var words = SqlTokenizer.Tokenize(query.Sql).Where(t => t.Kind == SqlTokenKind.Word).Select(t => t.Value.ToUpperInvariant()).ToList();
        if (Locks(words))
            return new NoPlan(NoPlanProblem.NotMeasurable, "A locking read is not run to measure it: it would hold its rows' locks while it runs.");
        if (!Reads.Contains(words[0]) || words.Any(Writes.Contains))
            return new NoPlan(NoPlanProblem.NotMeasurable, "Only reads are run to measure them: running a write would change the data.");
        if (request.Generic || request.Approximate)
            return new NoPlan(NoPlanProblem.NotMeasurable, "Measuring runs the query with the values the app sent, and they were not recorded whole: EnableSensitiveDataLogging() records them.");
        return request;
    }

    // FOR UPDATE, FOR NO KEY UPDATE, FOR SHARE and FOR KEY SHARE.
    private static bool Locks(List<string> words) =>
        words.Index().Any(w => w.Item == "FOR" && words.Skip(w.Index + 1).Take(3).Any(next => next is "UPDATE" or "SHARE"));

    private static int Statements(List<SqlToken> tokens)
    {
        var count = 0;
        var content = false;
        foreach (var token in tokens)
        {
            if (token is { Kind: SqlTokenKind.Symbol, Value: ";" })
            {
                count += content ? 1 : 0;
                content = false;
            }
            else if (token.Kind is not (SqlTokenKind.Whitespace or SqlTokenKind.Comment))
                content = true;
        }
        return count + (content ? 1 : 0);
    }

    private static string? FirstWord(List<SqlToken> tokens) =>
        tokens.FirstOrDefault(t => t.Kind is not (SqlTokenKind.Whitespace or SqlTokenKind.Comment) && t.Value != "(") is { Kind: SqlTokenKind.Word } word
            ? word.Value
            : null;

    // Parameters replaced, and the statement's own ";" left out: EXPLAIN takes one statement.
    private static string Rewrite(List<SqlToken> tokens, Func<string, string> parameter)
    {
        var sql = new StringBuilder();
        foreach (var token in tokens)
            sql.Append(token switch
            {
                { Kind: SqlTokenKind.Parameter } => parameter(Bare(token.Value)),
                { Kind: SqlTokenKind.Symbol, Value: ";" } => "",
                _ => token.Value,
            });
        return sql.ToString().Trim();
    }

    private readonly record struct Recorded(string Name, bool Found, object? Value);

    private static Recorded Value(QueryRecord query, string name)
    {
        var index = query.ParamNames.Select(Bare).ToList().IndexOf(name);
        return index >= 0 && index < query.Params.Length ? new(name, true, query.Params[index]) : new(name, false, null);
    }

    // What ParameterValue.Sanitize keeps in place of a value: a mark, a size, or a cut string or list.
    private static bool Whole(object? value, ImmutableDictionary<string, int> sizes, string name) => value switch
    {
        SqlPrivacy.Redacted => false,
        string text => !StandIn().IsMatch(text) && !(text.Length > 2_048 && text.EndsWith('…')),
        ImmutableArray<object?> items => items.Length >= sizes.GetValueOrDefault(name, items.Length) && items.All(item => Whole(item, sizes, name)),
        _ => true,
    };

    public static string Literal(object? value) => value switch
    {
        null => "NULL",
        bool flag => flag ? "TRUE" : "FALSE",
        // In brackets, so that "a-@p" never becomes the comment "a--5".
        long number => number < 0 ? $"({number.ToString(CultureInfo.InvariantCulture)})" : number.ToString(CultureInfo.InvariantCulture),
        double number when double.IsFinite(number) => number < 0 ? $"({number.ToString("R", CultureInfo.InvariantCulture)})" : number.ToString("R", CultureInfo.InvariantCulture),
        decimal number => number < 0 ? $"({number.ToString(CultureInfo.InvariantCulture)})" : number.ToString(CultureInfo.InvariantCulture),
        ImmutableArray<object?> items => Quote("{" + string.Join(",", items.Select(Element)) + "}"),
        _ => Quote(Convert.ToString(value, CultureInfo.InvariantCulture) ?? ""),
    };

    // An element of an array literal: '{1,2}', '{"a","b"}', with NULL bare.
    private static string Element(object? item) => item switch
    {
        null => "NULL",
        bool flag => flag ? "t" : "f",
        long or double or decimal => Convert.ToString(item, CultureInfo.InvariantCulture)!,
        _ => "\"" + (Convert.ToString(item, CultureInfo.InvariantCulture) ?? "").Replace("\\", "\\\\", StringComparison.Ordinal).Replace("\"", "\\\"", StringComparison.Ordinal) + "\"",
    };

    private static string Quote(string text) => "'" + text.Replace("'", "''", StringComparison.Ordinal) + "'";

    private static string Bare(string name) => name.TrimStart('@', ':', '$');

    [GeneratedRegex(@"^<(\d+ bytes|[\w`]+)>$")]
    private static partial Regex StandIn();

    /// <summary>A request to send, or why there is none.</summary>
    internal readonly struct Choice
    {
        public ExplainRequest? Request { get; private init; }
        public NoPlan? NoPlan { get; private init; }

        public static implicit operator Choice(ExplainRequest request) => new() { Request = request };

        public static implicit operator Choice(NoPlan noPlan) => new() { NoPlan = noPlan };
    }
}
