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

public sealed class SqlWriteTests
{
    [Theory]
    [InlineData("UPDATE \"Users\" SET \"Name\" = @p0 WHERE \"Id\" = @p1;", "Update", "@p1")]
    [InlineData("UPDATE \"Users\" AS u SET \"Name\" = @p WHERE u.\"Id\" = @id", "Update", "@id")]
    [InlineData("DELETE FROM \"Posts\" WHERE \"Id\" = @p0;", "Delete", "@p0")]
    [InlineData("DELETE FROM \"Posts\" AS p WHERE p.\"Id\" = @id", "Delete", "@id")]
    public void SaveChanges_and_ExecuteUpdate_or_ExecuteDelete_statements_give_their_table_and_key(string sql, string kind, string parameter)
    {
        var write = SqlWrite.Parse(sql)!;

        Assert.Equal(Enum.Parse<WriteKind>(kind), write.Kind);
        Assert.Equal([("Id", parameter)], write.Keys);
        Assert.False(write.OtherFilters);
    }

    [Fact]
    public void An_UPDATE_tells_which_values_are_parameters()
    {
        var write = SqlWrite.Parse("UPDATE \"Users\" AS u SET \"Name\" = @p, \"Visits\" = u.\"Visits\" + 1 WHERE u.\"Id\" = @id AND u.\"Version\" = @v")!;

        Assert.Equal([new SetValue("Name", "@p"), new SetValue("Visits", null)], write.Sets);
        Assert.Equal([("Id", "@id"), ("Version", "@v")], write.Keys);
    }

    [Theory]
    [InlineData("INSERT INTO \"Users\" (\"Name\") VALUES (@p0) RETURNING \"Id\";", true)]
    [InlineData("INSERT INTO \"Users\" (\"Name\") VALUES (@p0) RETURNING \"Id\"; INSERT INTO \"Users\" (\"Name\") VALUES (@p1) RETURNING \"Id\";", false)]
    [InlineData("SELECT 1", false)]
    public void Only_one_statement_is_read(string sql, bool read)
    {
        Assert.Equal(read, SqlWrite.Parse(sql) is { Kind: WriteKind.Insert, Table: "Users" });
    }
}
