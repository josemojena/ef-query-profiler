using EFQueryProfiler.Analysis;

namespace EFQueryProfiler.Tests.Analysis;

public sealed class SqlStatementTests
{
    [Fact]
    public void A_lookup_by_key_tells_its_table_key_columns_and_order()
    {
        var statement = SqlStatement.Parse("""
            SELECT p."Title", p."AuthorId" AS a
            FROM "Posts" AS p
            WHERE p."AuthorId" = @user_Id
            ORDER BY p."Id" DESC, p."Title"
            LIMIT 1
            """)!;

        Assert.Equal(("Posts", SelectKind.Columns, false, true), (statement.Table, statement.Select, statement.OtherFilters, statement.Limited));
        Assert.Equal(["Title", "AuthorId"], statement.Columns);
        Assert.Equal([("AuthorId", "@user_Id")], statement.Keys);
        Assert.Equal([new OrderColumn("Id", true), new OrderColumn("Title", false)], statement.Order);
    }

    [Theory]
    [InlineData("SELECT count(*)::int FROM \"Posts\" AS p WHERE p.\"AuthorId\" = @id", nameof(SelectKind.Count))]
    [InlineData("SELECT EXISTS (\n    SELECT 1\n    FROM \"Posts\" AS p\n    WHERE p.\"AuthorId\" = @id)", nameof(SelectKind.Exists))]
    [InlineData("SELECT lower(u.\"Name\") FROM \"Users\" AS u WHERE @id = u.\"Id\"", nameof(SelectKind.Other))]
    public void Counts_existence_checks_and_expressions_still_give_their_key(string sql, string select)
    {
        var statement = SqlStatement.Parse(sql)!;

        Assert.Equal(Enum.Parse<SelectKind>(select), statement.Select);
        Assert.Equal([sql.Contains("Posts") ? ("AuthorId", "@id") : ("Id", "@id")], statement.Keys);
    }

    [Theory]
    [InlineData("SELECT u.\"Id\" FROM \"Users\" AS u WHERE u.\"Id\" = @id AND u.\"Name\" LIKE 'a%'")]
    [InlineData("SELECT u.\"Id\" FROM \"Users\" AS u WHERE u.\"Id\" = @id OR u.\"Id\" = @other")]
    public void Any_other_condition_is_a_filter_to_keep(string sql)
    {
        var statement = SqlStatement.Parse(sql)!;

        Assert.True(statement.OtherFilters);
        Assert.True(statement.Keys.Length <= 1);
    }

    [Theory]
    [InlineData("SELECT u.\"Id\", p.\"Title\" FROM \"Users\" AS u LEFT JOIN \"Posts\" AS p ON u.\"Id\" = p.\"AuthorId\"")]
    [InlineData("UPDATE \"Users\" SET \"Name\" = @name WHERE \"Id\" = @id")]
    [InlineData("SELECT 1 UNION SELECT 2")]
    public void Joins_writes_and_set_operations_are_not_read(string sql)
    {
        Assert.Null(SqlStatement.Parse(sql));
    }
}
