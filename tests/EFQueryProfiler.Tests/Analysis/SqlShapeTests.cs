using EFQueryProfiler.Analysis;

namespace EFQueryProfiler.Tests.Analysis;

public sealed class SqlShapeTests
{
    [Theory]
    [InlineData("SELECT p.\"Title\" FROM \"Posts\" AS p WHERE p.\"AuthorId\" = @user_Id", "SELECT p.\"Title\" FROM \"Posts\" AS p WHERE p.\"AuthorId\" = ?")]
    [InlineData("-- request 7\nSELECT 1 /* tag */ WHERE name = 'O''Brien'", "SELECT ? WHERE name = ?")]
    [InlineData("SELECT * FROM t WHERE id IN (1, 2, 3)", "SELECT * FROM t WHERE id IN (?)")]
    [InlineData("SELECT * FROM t WHERE id = $1", "SELECT * FROM t WHERE id = ?")]
    [InlineData("SELECT \"Col 1\", t2.\"x\" FROM t2 WHERE n = 1.5e3", "SELECT \"Col 1\", t2.\"x\" FROM t2 WHERE n = ?")]
    [InlineData("SELECT '-- no comment', $$it's $1$$, E'it\\'s' FROM t", "SELECT ?, ?, ? FROM t")]
    [InlineData("/* outer /* inner */ still comment */ SELECT 1::int", "SELECT ?::int")]
    [InlineData("SELECT * FROM t WHERE (a, b) = (1, 2) AND id IN ( @p0 , @p1 )", "SELECT * FROM t WHERE (a, b) = (?) AND id IN (?)")]
    public void Normalizing_keeps_the_shape_and_drops_values_comments_and_parameters(string sql, string shape) =>
        Assert.Equal(shape, SqlShape.Normalize(sql));

    [Theory]
    [InlineData("SELECT p.\"Title\" FROM \"Posts\" AS p", "Posts")]
    [InlineData("INSERT INTO public.\"Users\" (\"Name\") VALUES (@p0)", "Users")]
    [InlineData("UPDATE users SET name = @p0", "users")]
    [InlineData("SELECT 1", null)]
    public void The_main_table_is_the_first_one_read_or_written(string sql, string? table) =>
        Assert.Equal(table, SqlShape.MainTable(sql));

    [Theory]
    [InlineData("BEGIN", true)]
    [InlineData("-- tag\nrollback to savepoint s1", true)]
    [InlineData("SELECT 'begin'", false)]
    public void Transaction_control_is_recognized(string sql, bool expected) =>
        Assert.Equal(expected, SqlShape.IsTransactionControl(sql));

    [Fact]
    public void Statements_with_the_same_shape_share_a_fingerprint()
    {
        var first = SqlShape.Fingerprint("SELECT * FROM t WHERE id = 1 -- first");
        var second = SqlShape.Fingerprint("SELECT *  FROM t\nWHERE id = 2");

        Assert.Equal(first, second);
        Assert.Matches("^[0-9a-f]{12}$", first);
        Assert.NotEqual(first, SqlShape.Fingerprint("SELECT * FROM t WHERE name = 'x'"));
    }
}
