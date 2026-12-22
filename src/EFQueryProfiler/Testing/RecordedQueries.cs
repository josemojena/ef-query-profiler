using System.Globalization;
using System.Text;
using EFQueryProfiler.Analysis;
using EFQueryProfiler.Output;
using EFQueryProfiler.Storage;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace EFQueryProfiler.Testing;

/// <summary>What one request asked the database, for a test to check.</summary>
public sealed class RecordedQueries
{
    private const int ListedStatements = 20;
    private const int ListedSqlLength = 200;

    private readonly Profile _profile;
    private readonly string? _root;

    internal RecordedQueries(Profile profile, string? root)
    {
        (_profile, _root) = (profile, root);
        Queries = [.. profile.Queries.Select(q => new RecordedQuery(q.Sql, q.Rows, q.Origin is [var frame, ..] ? Line(frame) : null))];
    }

    /// <summary>How many queries ran, as the panel counts them.</summary>
    public int Count => _profile.Summary.QueryCount + (_profile.Summary.UnrecordedQueries ?? 0);

    /// <summary>The queries in the order they ran; only the first 1,000 are kept.</summary>
    public IReadOnlyList<RecordedQuery> Queries { get; }

    /// <summary>Fails when the request ran more than <paramref name="limit"/> queries.</summary>
    /// <exception cref="QueryLimitException">It ran more.</exception>
    public RecordedQueries ShouldRunAtMost(int limit)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(limit);
        return Count <= limit ? this : throw new QueryLimitException(
            $"{Request} ran {Plural(Count, "query", "queries")}, and the limit is {Number(limit)}:{List(Statements())}");
    }

    /// <summary>
    /// Fails when the same statement ran more than <paramref name="moreThan"/> times, with other values
    /// or with the same ones. It is stricter than the panel's N+1, which waits for five: a test has few
    /// rows, and a loop over two users is the loop over two thousand. With one row there is no loop to
    /// see, so give the test two or more. The statements of one SaveChanges count as one.
    /// </summary>
    /// <exception cref="QueryLimitException">A statement ran more times.</exception>
    public RecordedQueries ShouldNotRepeat(int moreThan = 1)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(moreThan, 1);
        var repeated = Statements().Where(s => s.Runs > moreThan).ToList();
        return repeated.Count == 0 ? this : throw new QueryLimitException(
            $"{Request} ran the same statement more than {(moreThan == 1 ? "once" : $"{Number(moreThan)} times")}:{List(repeated)}");
    }

    /// <summary>The request and its statements, for the message of an assertion of your own.</summary>
    public override string ToString() =>
        $"{Request} ran {Plural(Count, "query", "queries")}{(Count == 0 ? "" : ":" + List(Statements()))}";

    private string Request => $"{_profile.Request.Method} {_profile.Request.Url}";

    private sealed record Statement(QueryRecord First, int Runs, string? Advice);

    private List<Statement> Statements()
    {
        var strict = _profile with
        {
            Warnings = ProfileAnalyzer.Analyze(_profile, new QueryProfilerOptions { NPlusOneThreshold = 2, SlowQueryMs = double.MaxValue }),
        };
        var fixes = N1Advisor.Fixes(strict, _root);
        return
        [
            .. _profile.Queries
                .GroupBy(q => q.Outcome == QueryOutcome.Completed && q.Fingerprint != "" && q.Source != CommandSource.Migrations && !SqlShape.IsTransactionControl(q.Sql)
                    ? q.Fingerprint
                    : q.Id)
                .Select(same =>
                {
                    var runs = ProfileAnalyzer.Runs(same);
                    var advice = runs == 1 ? null
                        : same.All(q => q.DuplicateKey is not null) && same.Select(q => q.DuplicateKey).Distinct().Count() == 1
                            ? "→ the same values every time: run it once and keep the result"
                            : TerminalFormat.Advice(fixes.GetValueOrDefault(same.First().Id));
                    return new Statement(same.First(), runs, advice);
                }),
        ];
    }

    private string List(List<Statement> statements)
    {
        var text = new StringBuilder();
        foreach (var statement in statements.Take(ListedStatements))
        {
            var (first, runs, advice) = statement;
            text.Append(CultureInfo.InvariantCulture, $"\n\n  {Number(runs)} × {TerminalFormat.Subject(_profile, first)}");
            if (first.Origin is [var frame, ..])
                text.Append(CultureInfo.InvariantCulture, $"  {Line(frame)}");
            text.Append(CultureInfo.InvariantCulture, $"\n      {TerminalFormat.ShortSql(first.Sql, ListedSqlLength)}");
            if (advice is not null)
                text.Append(CultureInfo.InvariantCulture, $"\n      {advice}");
        }
        if (statements.Count > ListedStatements)
            text.Append(CultureInfo.InvariantCulture, $"\n\n  and {Plural(statements.Count - ListedStatements, "more statement", "more statements")}");
        return text.ToString();
    }

    private static string Line(OriginFrame frame) => $"{frame.File}:{frame.Line.ToString(CultureInfo.InvariantCulture)}";

    private static string Number(int n) => n.ToString("N0", CultureInfo.InvariantCulture);

    private static string Plural(int n, string one, string many) => $"{Number(n)} {(n == 1 ? one : many)}";
}

/// <summary>One query of a request.</summary>
public sealed class RecordedQuery
{
    internal RecordedQuery(string sql, int? rows, string? source) => (Sql, Rows, Source) = (sql, rows, source);

    /// <summary>Its SQL, with its text literals hidden unless EnableSensitiveDataLogging() shows them.</summary>
    public string Sql { get; }

    /// <summary>The rows it read, when the provider says and your code read them all.</summary>
    public int? Rows { get; }

    /// <summary>The line of your code that ran it, as in <c>src/Users/UserQueries.cs:18</c>.</summary>
    public string? Source { get; }
}

/// <summary>A request asked the database for more than its test allows.</summary>
public sealed class QueryLimitException : Exception
{
    internal QueryLimitException(string message) : base(message)
    {
    }
}
