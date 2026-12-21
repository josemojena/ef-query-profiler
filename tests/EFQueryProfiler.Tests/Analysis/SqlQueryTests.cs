using EFQueryProfiler.Analysis;

namespace EFQueryProfiler.Tests.Analysis;

// The SQL is what EF Core 10 and Npgsql 10 sent for each LINQ query, as a probe printed it.
public sealed class SqlQueryTests
{
    [Fact]
    public void Paging_reads_its_order_limit_and_offset()
    {
        var block = SqlQuery.Parse("""
            SELECT i."Id", i."CreatedAt", i."Name", i."Note", i."Score"
            FROM "Items" AS i
            ORDER BY i."Name"
            LIMIT @p1 OFFSET @p
            """).Main;

        Assert.Equal(["Items"], block.Tables);
        Assert.Equal(new SqlColumn("Items", "Name"), Assert.Single(block.OrderBy).Column);
        Assert.Equal(new SqlOperand(OperandKind.Parameter, "p1"), block.Limit);
        Assert.Equal(new SqlOperand(OperandKind.Parameter, "p"), block.Offset);
        Assert.False(block.Filtered);
    }

    [Fact]
    public void Paging_inside_a_subquery_is_read_at_its_own_level()
    {
        var query = SqlQuery.Parse("""
            SELECT u0."Id", u0."Name", p."Id", p."Title"
            FROM (
                SELECT u."Id", u."Name"
                FROM "Users" AS u
                ORDER BY u."Name"
                LIMIT @p OFFSET @p0
            ) AS u0
            LEFT JOIN "Posts" AS p ON u0."Id" = p."AuthorId"
            ORDER BY u0."Name", u0."Id"
            """);

        Assert.Null(query.Main.Offset);
        var paged = Assert.Single(query.Blocks, b => b.Offset is not null);
        Assert.Equal(["Users"], paged.Tables);
        Assert.Equal(new SqlColumn("Users", "Name"), Assert.Single(paged.OrderBy).Column);
    }

    [Theory]
    [InlineData("""WHERE i."Name" LIKE @text_contains""", "LIKE", nameof(OperandKind.Parameter), "text_contains")]
    [InlineData("""WHERE i."Name" LIKE @pattern ESCAPE ''""", "LIKE", nameof(OperandKind.Parameter), "pattern")]
    [InlineData("""WHERE i."Name" ILIKE @pattern ESCAPE ''""", "ILIKE", nameof(OperandKind.Parameter), "pattern")]
    [InlineData("""WHERE i."Name" LIKE '%abc'""", "LIKE", nameof(OperandKind.Text), "'%abc'")]
    [InlineData("""WHERE i."Id" = ANY (@ids)""", "= ANY", nameof(OperandKind.Array), "ids")]
    [InlineData("""WHERE i."Score" <> 3""", "<>", nameof(OperandKind.Number), "3")]
    [InlineData("""WHERE i."Note" IS NULL""", "IS NULL", nameof(OperandKind.Null), "")]
    public void A_condition_names_its_column_operator_and_value(string where, string op, string kind, string text)
    {
        var condition = Assert.Single(SqlQuery.Parse($"""SELECT i."Id" FROM "Items" AS i {where}""").Main.Conditions);

        Assert.Equal(new SqlColumn("Items", condition.Column.Name), condition.Column);
        Assert.Equal(op, condition.Operator);
        Assert.Equal(Enum.Parse<OperandKind>(kind), condition.Value.Kind);
        Assert.Equal(text, condition.Value.Text);
        Assert.False(condition.Negated);
        Assert.Null(condition.Wrapper);
    }

    [Theory]
    [InlineData("""lower(i."Name") = @text""", "lower", "Name", """lower("Name")""")]
    [InlineData("""date_part('year', i."CreatedAt" AT TIME ZONE 'UTC')::int = 2024""", "date_part", "CreatedAt", """date_part('year', "CreatedAt" AT TIME ZONE 'UTC')::int""")]
    [InlineData("""i."Score"::text = @text""", "::text", "Score", "\"Score\"::text")]
    public void A_wrapped_column_keeps_its_wrapper_and_expression(string where, string wrapper, string column, string expression)
    {
        var condition = Assert.Single(SqlQuery.Parse($"""SELECT i."Id" FROM "Items" AS i WHERE {where}""").Main.Conditions);

        Assert.Equal(wrapper, condition.Wrapper);
        Assert.Equal(column, condition.Column.Name);
        Assert.Equal(expression, condition.Expression);
    }

    [Fact]
    public void Ef_cores_not_in_a_list_is_a_negated_array()
    {
        var conditions = SqlQuery.Parse("""
            SELECT i."Id" FROM "Items" AS i
            WHERE NOT (i."Id" = ANY (@ids) AND i."Id" = ANY (@ids) IS NOT NULL)
            """).Main.Conditions;

        Assert.All(conditions, c =>
        {
            Assert.True(c.Negated);
            Assert.Equal("= ANY", c.Operator);
            Assert.Equal(new SqlOperand(OperandKind.Array, "ids"), c.Value);
        });
    }

    [Fact]
    public void Ef_cores_not_in_a_subquery_is_a_negated_in_with_the_column_it_selects()
    {
        var condition = Assert.Single(SqlQuery.Parse("""
            SELECT i."Id" FROM "Items" AS i
            WHERE NOT (COALESCE(i."Id" IN (
                SELECT t."ItemId"
                FROM "Tags" AS t
            ), FALSE))
            """).Main.Conditions);

        Assert.True(condition.Negated);
        Assert.Equal("IN", condition.Operator);
        Assert.Equal(OperandKind.Subquery, condition.Value.Kind);
        Assert.Equal(new SqlColumn("Tags", "ItemId"), condition.Value.Selected);
    }

    [Fact]
    public void A_written_not_in_list_counts_its_values_and_its_null()
    {
        var condition = Assert.Single(SqlQuery.Parse("""SELECT i."Id" FROM "Items" AS i WHERE i."Note" NOT IN ('a', NULL)""").Main.Conditions);

        Assert.True(condition.Negated);
        Assert.Equal("IN", condition.Operator);
        Assert.Equal(new SqlOperand(OperandKind.List, Count: 2, HasNull: true), condition.Value);
    }

    [Fact]
    public void Each_side_of_an_or_is_an_alternative_and_between_keeps_its_and()
    {
        var conditions = SqlQuery.Parse("""
            SELECT i."Id" FROM "Items" AS i
            WHERE (i."Name" = @text OR i."Note" = @text) AND i."Score" BETWEEN 1 AND 5
            """).Main.Conditions;

        Assert.Equal(["Name", "Note", "Score"], conditions.Select(c => c.Column.Name));
        Assert.Equal([true, true, false], conditions.Select(c => c.Alternative));
        Assert.Equal("BETWEEN", conditions[2].Operator);
    }

    [Theory]
    [InlineData("""DELETE FROM "Tags" AS t""", nameof(SqlQueryKind.Delete), "Tags", false)]
    [InlineData("""UPDATE "Items" AS i SET "Score" = @p""", nameof(SqlQueryKind.Update), "Items", false)]
    [InlineData("""UPDATE "Users" SET "Name" = @p0 WHERE "Id" = @p1;""", nameof(SqlQueryKind.Update), "Users", true)]
    [InlineData("""DELETE FROM "Posts" AS p WHERE p."AuthorId" = @id""", nameof(SqlQueryKind.Delete), "Posts", true)]
    public void A_write_knows_its_table_and_whether_it_filters(string sql, string kind, string table, bool filtered)
    {
        var query = SqlQuery.Parse(sql);

        Assert.Equal(Enum.Parse<SqlQueryKind>(kind), query.Kind);
        Assert.Equal([table], query.Main.Tables);
        Assert.Equal(filtered, query.Main.Filtered);
    }

    [Fact]
    public void A_bare_column_of_a_write_without_alias_belongs_to_its_table()
    {
        var condition = Assert.Single(SqlQuery.Parse("""UPDATE "Users" SET "Name" = @p0 WHERE "Id" = @p1;""").Main.Conditions);

        Assert.Equal(new SqlColumn("Users", "Id"), condition.Column);
    }

    [Fact]
    public void An_order_key_knows_its_direction()
    {
        var keys = SqlQuery.Parse("""SELECT i."Id" FROM "Items" AS i ORDER BY i."Score" DESC NULLS LAST, i."Id" """).Main.OrderBy;

        Assert.Equal(["Score", "Id"], keys.Select(k => k.Column?.Name));
        Assert.Equal([true, false], keys.Select(k => k.Descending));
    }

    [Fact]
    public void Random_order_is_an_expression_not_a_column()
    {
        var key = Assert.Single(SqlQuery.Parse("""SELECT i."Id" FROM "Items" AS i ORDER BY random() LIMIT @p""").Main.OrderBy);

        Assert.Null(key.Column);
        Assert.Equal("random()", key.Expression);
    }

    [Fact]
    public void Words_in_comments_and_text_are_not_clauses()
    {
        var block = SqlQuery.Parse("""
            -- ORDER BY "Name" OFFSET 5000
            SELECT i."Id", 'WHERE x = 1 OFFSET 9000' AS "Label"
            FROM "Items" AS i /* LIMIT 1 WHERE */
            WHERE i."Note" = 'ORDER BY OFFSET'
            """).Main;

        Assert.Empty(block.OrderBy);
        Assert.Null(block.Offset);
        Assert.Null(block.Limit);
        var condition = Assert.Single(block.Conditions);
        Assert.Equal(new SqlColumn("Items", "Note"), condition.Column);
        Assert.Equal(OperandKind.Text, condition.Value.Kind);
    }

    [Fact]
    public void Quoted_aliases_and_names_that_look_like_keywords_still_resolve()
    {
        var block = SqlQuery.Parse("""
            SELECT "order"."Id" FROM "Order" AS "order"
            WHERE "order"."Limit" > @limit ORDER BY "order"."Offset"
            """).Main;

        Assert.Equal(new SqlColumn("Order", "Limit"), Assert.Single(block.Conditions).Column);
        Assert.Equal(new SqlColumn("Order", "Offset"), Assert.Single(block.OrderBy).Column);
        Assert.Null(block.Offset);
    }

    [Fact]
    public void A_join_s_conditions_are_read_apart_from_the_where()
    {
        var block = SqlQuery.Parse("""
            SELECT u."Name", p."Title"
            FROM "Users" AS u
            INNER JOIN "Posts" AS p ON u."Id" = p."AuthorId" AND p."Score" > 3
            LEFT JOIN "Tags" AS t ON t."PostId" = p."Id"
            WHERE u."Email" = @email
            """).Main;

        Assert.Equal([new SqlColumn("Users", "Email")], block.Conditions.Select(c => c.Column));
        Assert.Equal(
            [("Users", "Id", "Posts"), ("Posts", "Score", null), ("Tags", "PostId", "Posts")],
            block.Joins.Select(c => (c.Column.Table, c.Column.Name, c.Value.Selected?.Table)));
        Assert.All(block.Joins, c => Assert.Equal(SqlClause.Join, c.Clause));
    }

    [Theory]
    [InlineData("""SELECT count(*)::int FROM "Users" AS u""", true)]
    [InlineData("""SELECT COUNT(*) FROM "Users" AS u WHERE u."Score" > 1""", true)]
    [InlineData("""SELECT count(*)::int, max(u."Score") FROM "Users" AS u""", false)]
    [InlineData("""SELECT u."Id" FROM "Users" AS u""", false)]
    public void A_select_of_one_count_and_nothing_else_is_count_only(string sql, bool countOnly) =>
        Assert.Equal(countOnly, SqlQuery.Parse(sql).Main.CountOnly);

    [Theory]
    [InlineData("""u."Id" = @id""", nameof(ConditionKind.Equality))]
    [InlineData("""u."Id" = ANY (@ids)""", nameof(ConditionKind.Equality))]
    [InlineData("""u."Id" IN (1, 2)""", nameof(ConditionKind.Equality))]
    [InlineData("""u."Id" > 3""", nameof(ConditionKind.Range))]
    [InlineData("""u."Id" BETWEEN 1 AND 3""", nameof(ConditionKind.Range))]
    [InlineData("""u."Name" IS NOT NULL""", nameof(ConditionKind.Range))]
    [InlineData("""u."Name" IS NULL""", nameof(ConditionKind.Null))]
    [InlineData("""u."Name" LIKE @p""", nameof(ConditionKind.Pattern))]
    [InlineData("""u."Name" ILIKE @p""", nameof(ConditionKind.Pattern))]
    [InlineData("""u."Name" NOT LIKE @p""", nameof(ConditionKind.Negation))]
    [InlineData("""u."Id" <> 3""", nameof(ConditionKind.Negation))]
    [InlineData("""u."Id" NOT IN (1, 2)""", nameof(ConditionKind.Negation))]
    [InlineData("""NOT (u."Name" IS NULL)""", nameof(ConditionKind.Negation))]
    public void Each_condition_says_how_an_index_can_use_it(string condition, string kind) =>
        Assert.Equal(Enum.Parse<ConditionKind>(kind), Assert.Single(SqlQuery.Parse($"""SELECT u."Id" FROM "Users" AS u WHERE {condition}""").Main.Conditions).Kind);
}
