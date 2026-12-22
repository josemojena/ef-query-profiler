using System.Collections.Immutable;
using EFQueryProfiler.Analysis;
using EFQueryProfiler.Storage;

namespace EFQueryProfiler.Tests.Analysis;

// The session's sums, from profiles and analyses built by hand: SessionApiTests asks a real database.
public sealed class SessionAnalyzerTests
{
    [Fact]
    public void Each_statement_shape_counts_once_and_is_planned_through_its_median_run()
    {
        var profiles = new[]
        {
            Profile("a", "/users", Query("q_1", "SELECT 1 FROM \"Users\"", "users", 2), Query("q_2", "BEGIN", "begin", 1)),
            Profile("b", "/users", Query("q_1", "SELECT 1 FROM \"Users\"", "users", 9)),
            Profile("c", "/admin", Query("q_1", "SELECT 1 FROM \"Users\"", "users", 4), Query("q_2", "SELECT 1 FROM \"Posts\"", "posts", 30)),
        };

        var shapes = SessionAnalyzer.Shapes(profiles);

        Assert.Equal(["posts", "users"], shapes.Select(s => s.Shape.Fingerprint));
        var users = shapes[1].Shape;
        Assert.Equal((3, 15), (users.Runs, users.TotalMs));
        Assert.Equal(["/users", "/admin"], users.Routes);
        // 2, 4 and 9 ms: the 4 ms run, not the slowest.
        Assert.Equal(new QueryLink("c", "q_1"), users.Example);
    }

    [Fact]
    public void An_index_that_begins_another_is_folded_into_it_with_every_query_it_serves()
    {
        var byTag = Shape("tag", runs: 3, ms: 30);
        var byTagAndId = Shape("tag-id", runs: 1, ms: 50);
        var byName = Shape("name", runs: 2, ms: 5);
        List<(SessionShape, QueryAnalysis)> analyzed =
        [
            (byTag, Analysis(IndexFinding("IX_Notes_Tag", "Notes", "Tag"))),
            (byTagAndId, Analysis(IndexFinding("IX_Notes_Tag_Id", "Notes", "Tag", "Id"), IndexFinding("IX_Notes_Tag_Id", "Notes", "Tag", "Id"))),
            (byName, Analysis(IndexFinding("IX_Notes_Name", "Notes", "Name"), IndexFinding("IX_Notes_Owner", "Notes", "Owner") with { About = "table" })),
        ];

        var picks = SessionAnalyzer.Indexes(analyzed);

        Assert.Equal(["IX_Notes_Tag_Id", "IX_Notes_Name"], picks.Select(p => p.Name));
        var wide = picks[0];
        Assert.Equal(["IX_Notes_Tag"], wide.Covers);
        Assert.Equal((4, 80.0), (wide.Runs, wide.TotalMs));
        Assert.Equal([byTagAndId, byTag], wide.Shapes);
        Assert.Equal("modelBuilder.Entity<Note>()", picks[0].Code);
    }

    [Fact]
    public void An_index_begins_one_with_its_columns_first_in_any_direction_on_the_same_table()
    {
        List<(SessionShape, QueryAnalysis)> analyzed =
        [
            (Shape("c", 1, 3), Analysis(IndexFinding("IX_N_B_A", "N", "B", "A"))),
            (Shape("a", 1, 1), Analysis(IndexFinding("IX_N_A", "N", "A"))),
            (Shape("b", 1, 2), Analysis(IndexFinding("IX_N_A_B", "N", "A DESC", "B"))),
            (Shape("m", 1, 1), Analysis(IndexFinding("IX_M_A", "M", "A"))),
        ];

        var picks = SessionAnalyzer.Indexes(analyzed);

        // 3 ms each for the first two: the one with more runs first. M is another table.
        Assert.Equal(["IX_N_A_B", "IX_N_B_A", "IX_M_A"], picks.Select(p => p.Name));
        Assert.Equal(["IX_N_A"], picks[0].Covers);
        Assert.Empty(picks[1].Covers);
    }

    [Fact]
    public void Rules_add_up_their_queries_and_say_what_they_found_in_the_longest()
    {
        var quick = Shape("quick", runs: 10, ms: 2);
        var slow = Shape("slow", runs: 1, ms: 40);
        var long_ = Shape("long", runs: 1, ms: 500);
        List<(SessionShape, QueryAnalysis)> analyzed =
        [
            (long_, Analysis(Finding("random-order", Severity.Warning, "random"))),
            (quick, Analysis(Finding("full-scan-missing-index", Severity.Problem, "quick message"), Finding("never-analyzed", Severity.Info, "note"))),
            (slow, Analysis(
                Finding("full-scan-missing-index", Severity.Problem, "slow message"),
                Finding("deep-offset", Severity.Warning, "deep"),
                Finding("many-rows", Severity.Warning, "not counted") with { Unchecked = true })),
        ];

        var rules = SessionAnalyzer.Rules(analyzed);

        // Problems first, whatever the time: then warnings by time.
        Assert.Equal(["full-scan-missing-index", "random-order", "deep-offset", "never-analyzed"], rules.Select(r => r.Rule));
        Assert.Equal(("slow message", 2, 11, 42.0, slow.Example), (rules[0].Message, rules[0].Shapes, rules[0].Runs, rules[0].TotalMs, rules[0].Example));
    }

    [Fact]
    public void A_rule_weighs_as_much_as_its_worst_finding()
    {
        List<(SessionShape, QueryAnalysis)> analyzed =
        [
            (Shape("small", runs: 1, ms: 9), Analysis(Finding("multiplied-rows", Severity.Info, "small"))),
            (Shape("big", runs: 1, ms: 5), Analysis(Finding("multiplied-rows", Severity.Warning, "big"))),
        ];

        Assert.Equal(Severity.Warning, Assert.Single(SessionAnalyzer.Rules(analyzed)).Severity);
    }

    [Fact]
    public void Tables_count_the_queries_that_read_them_in_full()
    {
        var full = new PlanStep("Seq Scan", StepKind.Read) { Relation = "Notes", Access = Access.Full };
        var indexed = new PlanStep("Index Scan", StepKind.Read) { Relation = "Notes", Access = Access.Index };
        List<(SessionShape, QueryAnalysis)> analyzed =
        [
            (Shape("a", 2, 10), Analysis([], full)),
            (Shape("b", 1, 30), Analysis([], indexed)),
        ];

        var use = Assert.Single(SessionAnalyzer.Tables(analyzed));

        Assert.Equal(new TableUse("Notes", 2, 3, 40, 1), use);
    }

    private static Profile Profile(string token, string url, params QueryRecord[] queries) => new()
    {
        Token = token,
        Kind = ProfileKind.Api,
        Request = new RequestInfo("GET", url, null, null),
        Outcome = ProfileOutcome.Completed,
        StartedAt = 0,
        DurationMs = 1,
        Framework = new FrameworkInfo("aspnetcore", null),
        Queries = [.. queries],
        Summary = new ProfileSummary(queries.Length, 0, 0, 0, null),
    };

    private static QueryRecord Query(string id, string sql, string fingerprint, double ms) => new()
    {
        Id = id,
        Sql = sql,
        Fingerprint = fingerprint,
        StartMs = 0,
        DurationMs = ms,
        Outcome = QueryOutcome.Completed,
        Database = new DatabaseReference("AppDbContext", "postgres", false),
    };

    private static SessionShape Shape(string fingerprint, int runs, double ms) =>
        new(fingerprint, "SELECT …", runs, ms, ["/" + fingerprint], new QueryLink(fingerprint, "q_1"));

    private static QueryAnalysis Analysis(params Finding[] findings) => Analysis(findings, new PlanStep("Result", StepKind.Other));

    private static QueryAnalysis Analysis(Finding[] findings, PlanStep step) =>
        new("postgres", "18.0", new Plan("postgres", "18.0", false, false, false, null, [step], "[]"), null,
            [new CatalogTable("public", "Notes", 100, true, null, 0, 60, [], [], [], [])], [.. findings]);

    private static Finding Finding(string rule, Severity severity, string message) => new(rule, severity, "query", message);

    private static Finding IndexFinding(string name, string table, params string[] columns) =>
        new("full-scan-missing-index", Severity.Problem, "query", "m", table,
            Fix: new HintFix("index", "Add it.", "modelBuilder.Entity<Note>()", $"CREATE INDEX \"{name}\" …;", name, new IndexOn(table, [.. columns])));
}
