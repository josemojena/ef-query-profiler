using System.Reflection;
using EFQueryProfiler.Analysis;
using EFQueryProfiler.Capture;

namespace EFQueryProfiler.Tests.Analysis;

// docs/rules.md is the inventory: these tests keep it and the catalog from drifting apart.
public sealed class RuleInventoryTests
{
    private sealed record Row(string Rule, string Node, string Here, string Stage, string Positive, string Negative, string Notes);

    private static readonly List<Row> Rows = Read();

    [Fact]
    public void Every_static_rule_is_in_the_catalog_with_the_engine_the_inventory_gives()
    {
        var listed = Rows.Where(r => r.Stage == "15").Select(r => (r.Rule, r.Here)).Order();
        var catalog = HintRules.All.Select(r => (r.Id, r.Applies)).Order();

        Assert.Equal(catalog, listed);
    }

    [Fact]
    public void Every_rule_that_asks_the_database_is_in_the_catalog_with_the_engine_the_inventory_gives()
    {
        var listed = Rows.Where(r => r.Stage is "16" or "17").Select(r => (r.Rule, r.Here)).Order();
        var catalog = PlanRules.All.Select(r => (r.Id, r.Applies)).Order();

        Assert.Equal(catalog, listed);
    }

    [Theory]
    [InlineData("15", typeof(HintRulesTests))]
    [InlineData("16", typeof(PlanRulesTests))]
    [InlineData("17", typeof(PlanRulesTests))]
    public void Every_rule_names_a_positive_and_a_negative_test_that_exist(string stage, Type tests)
    {
        var names = tests.GetMethods(BindingFlags.Public | BindingFlags.Instance)
            .Where(m => m.GetCustomAttributes<FactAttribute>().Any())
            .Select(m => m.Name)
            .ToHashSet();

        Assert.All(Rows.Where(r => r.Stage == stage), row =>
        {
            Assert.Contains(row.Positive, names);
            Assert.Contains(row.Negative, names);
        });
    }

    [Fact]
    public void Every_rule_left_for_later_says_why_and_when()
    {
        Assert.All(Rows.Where(r => r.Stage is not ("15" or "16" or "17")), row =>
        {
            Assert.Equal("20", row.Stage);
            Assert.Equal(("—", "—", "—"), (row.Here, row.Positive, row.Negative));
            Assert.NotEmpty(row.Notes);
        });
    }

    [Fact]
    public void The_inventory_lists_every_common_and_postgres_rule_of_the_node_version()
    {
        // Common rules run on every engine or on several; PostgreSQL's own name one engine.
        var ported = Rows.Where(r => r.Node != "—").ToList();
        var common = ported.Count(r => r.Node == "*" || r.Node.Contains(' ', StringComparison.Ordinal));

        Assert.Equal((29, 31), (common, ported.Count - common));
    }

    private static List<Row> Read()
    {
        var path = Path.Combine(SourceOrigin.FindRoot(AppContext.BaseDirectory), "docs", "rules.md");
        return
        [
            .. File.ReadLines(path)
                .Where(line => line.StartsWith("| `", StringComparison.Ordinal))
                .Select(line => line.Split('|').Skip(1).SkipLast(1).Select(cell => cell.Trim().Trim('`')).ToArray())
                .Select(cells => new Row(cells[0], cells[1], cells[2], cells[3], cells[4], cells[5], cells[6])),
        ];
    }
}
