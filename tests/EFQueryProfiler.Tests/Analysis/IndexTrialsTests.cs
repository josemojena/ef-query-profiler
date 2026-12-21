using EFQueryProfiler.Analysis;

namespace EFQueryProfiler.Tests.Analysis;

public sealed class IndexTrialsTests
{
    [Theory]
    [InlineData("""CREATE INDEX "IX_Users_Email" ON "public"."Users" ("Email");""", """CREATE INDEX "trial" ON "public"."Users" ("Email");""")]
    [InlineData("""CREATE INDEX "IX_Users_Name_pattern" ON "public"."Users" ("Name" text_pattern_ops);""", """CREATE INDEX "trial" ON "public"."Users" ("Name" text_pattern_ops);""")]
    [InlineData("""CREATE INDEX "IX_a""b" ON "public"."T" ("a");""", """CREATE INDEX "trial" ON "public"."T" ("a");""")]
    [InlineData("""CREATE INDEX "IX_T_a" ON "public"."T" ("a"); DROP TABLE "T";""", null)]
    [InlineData("""CREATE EXTENSION IF NOT EXISTS pg_trgm; CREATE INDEX "IX" ON "T" USING gin ("a" gin_trgm_ops);""", null)]
    [InlineData("""DROP INDEX "IX_T_a";""", null)]
    public void Only_one_plain_create_index_is_run_under_the_trial_name(string sql, string? expected) =>
        Assert.Equal(expected, IndexTrials.Rename(sql, "trial"));

    [Fact]
    public void An_index_serves_when_it_looks_rows_up_or_gives_them_in_order_without_a_sort()
    {
        var lookup = Plan(Read("trial", lookup: "(\"Email\" = 'x')"));
        var ordered = Plan(Step("Limit", StepKind.Limit, Read("trial")));
        var wholeThenSorted = Plan(Step("Sort", StepKind.Sort, Read("trial")));
        var other = Plan(Read("PK_Users", lookup: "(\"Id\" = 1)"));

        Assert.Equal((true, true, false, false), (IndexTrials.Serves(lookup, "trial"), IndexTrials.Serves(ordered, "trial"), IndexTrials.Serves(wholeThenSorted, "trial"), IndexTrials.Serves(other, "trial")));
        Assert.Equal((true, false), (IndexTrials.Uses(wholeThenSorted, "trial"), IndexTrials.Uses(other, "trial")));
    }

    [Fact]
    public void The_plan_with_the_index_names_it_as_the_fix_does()
    {
        var plan = Plan(Step("Limit", StepKind.Limit, Read("trial"))) with { Raw = """[{"Index Name": "trial"}]""" };

        var renamed = IndexTrials.Renamed(plan, "trial", "IX_Users_Email");

        Assert.Equal("IX_Users_Email", renamed.Steps[0].Children[0].Index);
        Assert.Equal("""[{"Index Name": "IX_Users_Email"}]""", renamed.Raw);
    }

    [Fact]
    public void Runs_are_summed_up_by_their_median()
    {
        var runs = new TrialRuns([9, 1, 5], [3, 2]);

        Assert.Equal((5, 3), (runs.BeforeMs, runs.AfterMs));
        Assert.Null(new TrialRuns([], []).BeforeMs);
    }

    private static Plan Plan(params PlanStep[] steps) => new("postgres", "18.0", false, false, false, null, [.. steps], "[]");

    private static PlanStep Step(string label, StepKind kind, params PlanStep[] children) => new(label, kind) { Children = [.. children] };

    private static PlanStep Read(string index, string? lookup = null) =>
        new("Index Scan", StepKind.Read) { Relation = "Users", Access = Access.Index, Index = index, Lookup = lookup };
}
