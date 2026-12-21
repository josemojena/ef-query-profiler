using EFQueryProfiler.Storage;

namespace EFQueryProfiler.Tests.Storage;

public sealed class SqlShapeTests
{
    [Theory]
    [InlineData("SELECT p.\"Title\" FROM \"Posts\" AS p WHERE p.\"AuthorId\" = @user_Id", "SELECT p.\"Title\" FROM \"Posts\" AS p WHERE p.\"AuthorId\" = ?")]
    [InlineData("-- request 7\nSELECT 1 /* tag */ WHERE name = 'O''Brien'", "SELECT ? WHERE name = ?")]
    [InlineData("SELECT * FROM t WHERE id IN (1, 2, 3)", "SELECT * FROM t WHERE id IN (?)")]
    [InlineData("SELECT * FROM t WHERE id = $1", "SELECT * FROM t WHERE id = ?")]
    public void Normalizing_keeps_the_shape_and_drops_values_comments_and_parameters(string sql, string shape) =>
        Assert.Equal(shape, SqlShape.Normalize(sql));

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
