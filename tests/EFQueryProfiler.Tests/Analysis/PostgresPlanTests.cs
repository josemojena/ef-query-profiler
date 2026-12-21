using EFQueryProfiler.Analysis;

namespace EFQueryProfiler.Tests.Analysis;

// Plans/*.json are PostgreSQL 18's answers to EXPLAIN (FORMAT JSON) on the sample's database.
public sealed class PostgresPlanTests
{
    [Fact]
    public void A_page_reads_every_row_sorts_them_and_keeps_a_few()
    {
        var limit = Assert.Single(Read("limit-sort-seq"));

        Assert.Equal(("Limit", StepKind.Limit, 10.0), (limit.Label, limit.Kind, limit.Rows));
        var sort = Assert.Single(limit.Children);
        Assert.Equal(StepKind.Sort, sort.Kind);
        Assert.Equal(["\"Name\""], sort.Keys!.Value);
        var scan = Assert.Single(sort.Children);
        Assert.Equal((StepKind.Read, Access.Full, "Users", "u"), (scan.Kind, scan.Access, scan.Relation, scan.Table));
        Assert.Equal("((\"Name\")::text ~~ '%a%'::text)", scan.Filter);
    }

    [Fact]
    public void An_index_scan_names_its_index_and_what_it_looks_up()
    {
        var scan = Assert.Single(Assert.Single(Read("index-scan")).Children);

        Assert.Equal((Access.Index, "IX_Posts_AuthorId", "(\"AuthorId\" = 3)"), (scan.Access, scan.Index, scan.Lookup));
    }

    [Fact]
    public void A_bitmap_read_takes_its_index_from_the_scan_under_it()
    {
        var heap = Assert.Single(Read("bitmap"));

        Assert.Equal((StepKind.Read, Access.Index, "PK_Users"), (heap.Kind, heap.Access, heap.Index));
        Assert.Equal("(\"Id\" = ANY ('{1,2,3}'::integer[]))", heap.Lookup);
        Assert.Equal(StepKind.Other, Assert.Single(heap.Children).Kind);
    }

    [Fact]
    public void A_hash_join_names_its_type_and_condition()
    {
        var join = Assert.Single(Read("hash-join"));

        Assert.Equal(("Hash Join (Inner)", StepKind.Join, "(p.\"AuthorId\" = u.\"Id\")"), (join.Label, join.Kind, join.Lookup));
        Assert.Equal(["Seq Scan", "Hash"], join.Children.Select(c => c.Label));
        // Only a measured plan knows how many batches a hash took.
        Assert.Equal((null, null), (join.Children[1].Batches, join.Children[1].OnDisk));
    }

    [Fact]
    public void A_hashed_group_is_a_hash_aggregate_with_its_keys()
    {
        var group = Assert.Single(Read("group"));

        Assert.Equal(("HashAggregate", StepKind.Group), (group.Label, group.Kind));
        Assert.Equal(["\"AuthorId\""], group.Keys!.Value);
    }

    [Fact]
    public void A_write_is_named_by_its_operation_and_table()
    {
        var update = Assert.Single(Read("update"));

        Assert.Equal(("Update", StepKind.Write, "Users"), (update.Label, update.Kind, update.Relation));
        Assert.Equal("PK_Users", Assert.Single(update.Children).Index);
    }

    [Fact]
    public void A_measured_plan_gives_totals_over_its_loops_and_where_the_time_went()
    {
        var json = File.ReadAllText(Path("measured"));
        var join = Assert.Single(PostgresPlan.Read(json));

        var measured = Assert.IsType<MeasuredStep>(join.Measured);
        Assert.Equal((0.0, 1.0, 0.01), (measured.Rows, measured.Loops, measured.Ms));
        Assert.Equal(12, join.Children[0].Measured?.RemovedByFilter);
        Assert.Equal(0, join.Children[1].Measured?.Loops);
        Assert.Equal(new PlanTiming(0.542, 0.037, null), PostgresPlan.Timing(json));
        Assert.Null(PostgresPlan.Timing(File.ReadAllText(Path("hash-join"))));
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("[{}]")]
    public void An_answer_without_a_plan_has_no_steps(string json) =>
        Assert.Empty(PostgresPlan.Read(json));

    [Fact]
    public void Every_step_comes_once_parents_first() =>
        Assert.Equal(["Hash Join (Inner)", "Seq Scan", "Hash", "Seq Scan"], Read("hash-join")[0].All().Select(s => s.Label));

    private static System.Collections.Immutable.ImmutableArray<PlanStep> Read(string name) => PostgresPlan.Read(File.ReadAllText(Path(name)));

    private static string Path(string name) => System.IO.Path.Combine(AppContext.BaseDirectory, "Analysis", "Plans", name + ".json");
}
