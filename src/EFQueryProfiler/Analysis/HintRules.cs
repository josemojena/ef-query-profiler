using System.Collections.Immutable;
using System.Globalization;
using Microsoft.EntityFrameworkCore.Metadata;
using static EFQueryProfiler.Analysis.Evidence;
using static EFQueryProfiler.Analysis.Severity;

namespace EFQueryProfiler.Analysis;

/// <summary>
/// The hints a statement gives without asking the database. Each rule speaks only on what it can
/// see; when a value it needs is hidden, it says so instead of guessing.
/// </summary>
internal static class HintRules
{
    public const int DeepOffset = 1000;
    public const int ManyRows = 1000;
    public const int LongList = 200;
    public const int HugeList = 1000;

    private const string Pagination = "https://learn.microsoft.com/ef/core/querying/pagination";
    private const string ShowValues = "EnableSensitiveDataLogging() shows it.";

    // Casts that keep a text column's B-tree index usable: they change the type's name, not the order.
    private static readonly HashSet<string> HarmlessCasts = ["::text", "::varchar", "::bpchar", "::citext"];

    /// <summary>An index on the column serves a condition that wraps it this way: not at all, or in a cast that only relabels text.</summary>
    public static bool Usable(string? wrapper) => wrapper is null || HarmlessCasts.Contains(wrapper);

    public static readonly ImmutableArray<IQueryRule> All =
    [
        new QueryRule(
            "deep-offset", "*", Warning, Values,
            "OFFSET makes the database read every row before the page and throw them away, so each page costs more than the one before.",
            ".Where(p => p.Id > lastId).OrderBy(p => p.Id).Take(pageSize)",
            Pagination + "#keyset-pagination",
            DeepOffsetCheck),
        new QueryRule(
            "paging-without-order", "*", Warning, Sql,
            "Without ORDER BY the database returns rows in whatever order it finds them, which can change between calls.",
            ".OrderBy(p => p.Id).Skip(page * pageSize).Take(pageSize)",
            Pagination,
            PagingWithoutOrderCheck),
        new QueryRule(
            "unstable-order", "*", Warning, Model,
            "Rows that tie on every ORDER BY column can come in either order, so the same row can land on two pages or on none.",
            ".OrderBy(p => p.CreatedAt).ThenBy(p => p.Id)",
            Pagination,
            UnstableOrderCheck),
        new QueryRule(
            "leading-wildcard", "postgres", Warning, Values,
            "A B-tree index finds text by its start, so a pattern that starts with % or _ makes PostgreSQL read every row.",
            "HasIndex(p => p.Title).HasMethod(\"gin\").HasOperators(\"gin_trgm_ops\")",
            "https://www.postgresql.org/docs/current/pgtrgm.html#PGTRGM-INDEX",
            LeadingWildcardCheck),
        new QueryRule(
            "insensitive-match", "postgres", Warning, Sql,
            "ILIKE compares without case, which a B-tree index cannot do from a pattern that starts with a letter, so PostgreSQL reads every row.",
            "HasIndex(p => p.Title).HasMethod(\"gin\").HasOperators(\"gin_trgm_ops\")",
            "https://www.postgresql.org/docs/current/pgtrgm.html#PGTRGM-INDEX",
            InsensitiveMatchCheck),
        new QueryRule(
            "short-pattern", "postgres", Info, Values,
            "A trigram index looks up runs of three characters: a pattern without one gives it nothing to look up.",
            "if (text.Length >= 3) query = query.Where(p => p.Title.Contains(text));",
            "https://www.postgresql.org/docs/current/pgtrgm.html#PGTRGM-INDEX",
            ShortPatternCheck),
        new QueryRule(
            "function-on-column", "*", Warning, Sql,
            "An index holds the column's values, not a function of them, so wrapping the column makes the database compute it for every row.",
            ".Where(p => p.CreatedAt >= start && p.CreatedAt < end)",
            "https://www.postgresql.org/docs/current/indexes-expressional.html",
            FunctionOnColumnCheck),
        new QueryRule(
            "or-across-columns", "postgres", Info, Sql,
            "One index serves one side of an OR: the rows of the other side need an index of their own.",
            "db.Posts.Where(p => p.Title == text).Union(db.Posts.Where(p => p.Body == text))",
            "https://www.postgresql.org/docs/current/indexes-bitmap-scans.html",
            OrAcrossColumnsCheck),
        new QueryRule(
            "not-equal", "postgres", Info, Sql,
            "An index finds rows by the values they have: a condition on the values they lack, with nothing else to narrow the read, reads every row.",
            ".Where(p => p.Status == Status.Published)",
            "https://www.postgresql.org/docs/current/indexes-types.html#INDEXES-TYPES-BTREE",
            NotEqualCheck),
        new QueryRule(
            "equals-null", "*", Problem, Sql,
            "Compared with NULL, = and <> give unknown, never true, so no row passes.",
            ".Where(p => p.PublishedAt == null)",
            "https://www.postgresql.org/docs/current/functions-comparison.html",
            EqualsNullCheck),
        new QueryRule(
            "not-in-subquery", "postgres", Warning, Sql,
            "PostgreSQL cannot run NOT IN with a subquery as an anti join, as it does NOT EXISTS: it checks the subquery's rows for every row.",
            ".Where(u => !db.Posts.Any(p => p.AuthorId == u.Id))",
            "https://www.postgresql.org/docs/current/functions-subquery.html#FUNCTIONS-SUBQUERY-NOTIN",
            NotInSubqueryCheck),
        new QueryRule(
            "not-in-null", "*", Problem, Sql,
            "x NOT IN (…, NULL) compares x with NULL too, which is never true, so no row passes.",
            ".Where(p => p.Status != null && !statuses.Contains(p.Status))",
            "https://www.postgresql.org/docs/current/functions-comparisons.html#FUNCTIONS-COMPARISONS-NOT-IN",
            NotInNullCheck),
        new QueryRule(
            "long-in-list", "*", Info, Sql,
            "Each value written in the SQL is its own lookup, and every new length is a new SQL text for the database to plan.",
            ".Where(p => ids.Contains(p.Id))",
            null,
            LongInListCheck),
        new QueryRule(
            "huge-in-list", "*", Warning, Sql,
            "Lists this long usually come from loading a relation for many parent rows, and they grow with the data.",
            ".Include(u => u.Posts)",
            "https://learn.microsoft.com/ef/core/querying/related-data/eager",
            HugeInListCheck),
        new QueryRule(
            "random-order", "*", Warning, Sql,
            "ORDER BY random() gives every row a random number and sorts them all, however few it returns.",
            ".Where(p => p.Id >= randomId).OrderBy(p => p.Id).Take(1)",
            "https://www.postgresql.org/docs/current/sql-select.html#SQL-FROM",
            RandomOrderCheck),
        new QueryRule(
            "many-rows", "*", Warning, Rows,
            "Every row returned is sent, read and built into an object, whether the page shows it or not.",
            ".OrderBy(p => p.Id).Take(pageSize)",
            Pagination,
            ManyRowsCheck),
        new QueryRule(
            "multiplied-rows", "*", Warning, Model,
            "One query joins each collection to the same rows, so the database returns every combination of them: the sizes multiply instead of adding up.",
            ".Include(u => u.Posts).Include(u => u.Comments).AsSplitQuery()",
            "https://learn.microsoft.com/ef/core/querying/single-split-queries",
            MultipliedRowsCheck),
        new QueryRule(
            "write-every-row", "*", Warning, Sql,
            "An UPDATE or DELETE without WHERE changes every row of the table: ExecuteUpdate and ExecuteDelete send one when no Where comes before them.",
            "db.Posts.Where(p => p.AuthorId == id).ExecuteDeleteAsync()",
            "https://learn.microsoft.com/ef/core/saving/execute-insert-update-delete",
            WriteEveryRowCheck),
    ];

    private static IEnumerable<Hint> DeepOffsetCheck(HintContext c)
    {
        foreach (var block in c.Sql.Blocks)
        {
            if (block.Offset is not { } offset)
                continue;
            if (c.Number(offset) is { } skipped)
            {
                if (skipped >= DeepOffset)
                    yield return new Hint(
                        $"Skips {Count(skipped)} rows to return the next ones: every page reads all the rows before it.",
                        One(block), Fix: Keyset(c, block));
            }
            else if (c.Hidden(offset))
                yield return new Hint($"Skips rows by OFFSET, and how many is hidden, so a deep page could not be checked: {ShowValues}", One(block), Unchecked: true);
        }
    }

    private static IEnumerable<Hint> PagingWithoutOrderCheck(HintContext c)
    {
        foreach (var block in c.Sql.Blocks)
            if (block.Kind == SqlQueryKind.Select && block.OrderBy.IsEmpty && Paged(c, block))
            {
                var skipped = c.Number(block.Offset!) is { } n ? Count(n) + " rows" : "rows";
                var key = KeyOf(c, block);
                yield return new Hint(
                    $"Skips {skipped} with no ORDER BY: the rows come in no fixed order, so pages can repeat or miss rows.",
                    One(block),
                    Fix: new HintFix("order", "Order by a unique key before Skip and Take.", key is null ? null : $".OrderBy({key.Value.Letter} => {key.Value.Letter}.{key.Value.Property.Name})"));
            }
    }

    private static IEnumerable<Hint> UnstableOrderCheck(HintContext c)
    {
        foreach (var block in c.Sql.Blocks)
        {
            if (block.OrderBy.IsEmpty || !Paged(c, block) || block.Tables is not [var table] || c.Table(table) is not { } mapped)
                continue;
            if (block.OrderBy.Any(key => key.Column?.Table != table))
                continue;
            var fixedColumns = block.Conditions
                .Where(x => x is { Operator: "=", Negated: false, Alternative: false, Wrapper: null } && x.Column.Table == table
                    && x.Value.Kind is OperandKind.Parameter or OperandKind.Number or OperandKind.Text)
                .Select(x => x.Column.Name);
            if (Unique(mapped, block.OrderBy.Select(key => key.Column!.Name).Concat(fixedColumns)))
                continue;
            var key = KeyOf(c, block);
            yield return new Hint(
                $"Pages through \"{table}\" ordered by {string.Join(", ", block.OrderBy.Select(k => k.Expression))}, which several rows can share: rows with the same values can land on either page, so pages can repeat or miss rows.",
                table,
                Fix: new HintFix("tiebreak", "Add a unique column, such as the key, last in the order.", key is null ? null : $".ThenBy({key.Value.Letter} => {key.Value.Letter}.{key.Value.Property.Name})"));
        }
    }

    private static IEnumerable<Hint> LeadingWildcardCheck(HintContext c)
    {
        foreach (var x in Conditions(c))
        {
            if (x.Operator != "LIKE")
                continue;
            switch (LeadingWildcard(c, x.Value))
            {
                case null:
                    yield return new Hint($"\"{x.Column.Name}\" LIKE with a hidden pattern: whether it starts with % could not be checked. {ShowValues}", x.Column.Table, x.Column.Name, Unchecked: true);
                    break;
                case true when !(c.TextOf(x.Value) is { } pattern && FewTrigrams(pattern)):
                    yield return new Hint($"LIKE with % first on \"{x.Column.Name}\": a B-tree index only finds a fixed start, so every row is read.", x.Column.Table, x.Column.Name, Trigram(c, x));
                    break;
            }
        }
    }

    private static IEnumerable<Hint> InsensitiveMatchCheck(HintContext c)
    {
        foreach (var x in Conditions(c))
            if (x.Operator == "ILIKE" && !(c.TextOf(x.Value) is { } pattern && FewTrigrams(pattern)))
                yield return new Hint(
                    $"ILIKE on \"{x.Column.Name}\", which EF.Functions.ILike sends: a B-tree index serves it only when the pattern starts with a character that has no case, so every row is read.",
                    x.Column.Table, x.Column.Name, Trigram(c, x));
    }

    private static IEnumerable<Hint> ShortPatternCheck(HintContext c)
    {
        foreach (var x in Conditions(c))
        {
            if (x.Operator is not ("LIKE" or "ILIKE") || c.TextOf(x.Value) is not { } pattern || !FewTrigrams(pattern))
                continue;
            if (x.Operator == "LIKE" && LeadingWildcard(c, x.Value) != true)
                continue;
            yield return new Hint(
                $"The pattern on \"{x.Column.Name}\" has no run of three characters, so even a trigram index has nothing to look up and reads all of itself.",
                x.Column.Table, x.Column.Name,
                new HintFix("min-length", "Search once the text has three characters or more."));
        }
    }

    private static IEnumerable<Hint> NotEqualCheck(HintContext c)
    {
        foreach (var block in c.Sql.Blocks)
        {
            // Another condition that narrows the read leaves the negation to filter what it finds.
            if (block.Conditions.Any(x => x is { Negated: false, Alternative: false, Wrapper: null }
                    && x.Operator is "=" or "<" or ">" or "<=" or ">=" or "BETWEEN" or "IN" or "= ANY" or "IS NULL"))
                continue;
            foreach (var x in block.Conditions)
            {
                var op = x switch
                {
                    { Negated: false, Operator: "<>" or "!=" } => x.Operator,
                    { Negated: true, Operator: "IN" or "= ANY", Value.Kind: not OperandKind.Subquery } => "NOT IN",
                    _ => null,
                };
                if (op is not null)
                    yield return new Hint(
                        $"\"{x.Column.Name}\" {op} …: a B-tree index finds rows by the values they have, not by the ones they lack, so this condition does not narrow the read.",
                        x.Column.Table, x.Column.Name);
            }
        }
    }

    private static IEnumerable<Hint> EqualsNullCheck(HintContext c)
    {
        foreach (var x in Conditions(c))
            if (x is { Operator: "=" or "<>" or "!=", Value.Kind: OperandKind.Null })
                yield return new Hint(
                    $"\"{x.Column.Name}\" {x.Operator} NULL is never true: NULL is compared with IS NULL or IS NOT NULL.",
                    x.Column.Table, x.Column.Name,
                    new HintFix("is-null", $"Write \"{x.Column.Name}\" {(x.Operator == "=" ^ x.Negated ? "IS NULL" : "IS NOT NULL")}."));
    }

    private static IEnumerable<Hint> OrAcrossColumnsCheck(HintContext c)
    {
        foreach (var block in c.Sql.Blocks)
        {
            var columns = block.Conditions.Where(x => x.Alternative).Select(x => x.Column).Distinct().ToList();
            if (columns.Count < 2)
                continue;
            yield return new Hint(
                $"OR between {string.Join(" and ", columns.Select(column => $"\"{column.Name}\""))}: an index on one column cannot find the rows of the other side.",
                One(block),
                Fix: new HintFix("index-each-side", "Give each side its own index, so PostgreSQL can combine them, or run each side as its own query and join them with Union()."));
        }
    }

    private static IEnumerable<Hint> RandomOrderCheck(HintContext c)
    {
        foreach (var block in c.Sql.Blocks)
            if (block.Limit is not null && block.OrderBy.Any(key => key.Column is null && key.Expression.Equals("random()", StringComparison.OrdinalIgnoreCase)))
            {
                var key = KeyOf(c, block);
                yield return new Hint(
                    "ORDER BY random() reads and sorts every row to return a few.",
                    One(block),
                    Fix: new HintFix(
                        "random-key",
                        "Pick a random key in the app and read from it: rows after a gap in the keys come up more often, which most uses accept.",
                        key is null ? null : $".Where({key.Value.Letter} => {key.Value.Letter}.{key.Value.Property.Name} >= randomId).OrderBy({key.Value.Letter} => {key.Value.Letter}.{key.Value.Property.Name}).Take(1)"));
            }
    }

    // True for EF Core's Contains and EndsWith and for a pattern seen to start with a wildcard; null when it is hidden.
    private static bool? LeadingWildcard(HintContext c, SqlOperand value) => value.Kind switch
    {
        OperandKind.Parameter when value.Text.EndsWith("_contains", StringComparison.Ordinal) || value.Text.EndsWith("_endswith", StringComparison.Ordinal) => true,
        OperandKind.Parameter when value.Text.EndsWith("_startswith", StringComparison.Ordinal) => false,
        OperandKind.Parameter or OperandKind.Text => c.Hidden(value) ? null : c.TextOf(value) is ['%' or '_', ..],
        _ => false,
    };

    // A trigram index looks up runs of three characters: a shorter run gives it nothing to find.
    private static bool FewTrigrams(string pattern)
    {
        var (longest, run) = (0, 0);
        for (var i = 0; i < pattern.Length; i++)
        {
            if (pattern[i] is '%' or '_')
            {
                run = 0;
                continue;
            }
            if (pattern[i] == '\\' && i + 1 < pattern.Length)
                i++;
            longest = Math.Max(longest, ++run);
        }
        return longest < 3;
    }

    private static IEnumerable<Hint> FunctionOnColumnCheck(HintContext c)
    {
        foreach (var x in Conditions(c))
        {
            if (Usable(x.Wrapper) || x.Wrapper is not { } wrapper)
                continue;
            var named = wrapper.StartsWith("::", StringComparison.Ordinal) ? $"The cast {wrapper}" : $"{wrapper}()";
            yield return new Hint(
                $"{named} on \"{x.Column.Name}\" hides the column from its index: compare the column itself, or index the same expression.",
                x.Column.Table, x.Column.Name, ExpressionIndex(x));
        }
    }

    private static IEnumerable<Hint> NotInSubqueryCheck(HintContext c)
    {
        foreach (var x in Conditions(c))
            if (x is { Negated: true, Operator: "IN", Value.Kind: OperandKind.Subquery })
                yield return new Hint(
                    "NOT IN with a subquery cannot run as an anti join the way NOT EXISTS does: PostgreSQL checks the subquery's rows for every row.",
                    x.Column.Table, x.Column.Name,
                    new HintFix("not-exists", "Ask for the rows with no match with !Any(), which EF Core sends as NOT EXISTS.", NotExistsCode(c, x)));
    }

    private static IEnumerable<Hint> NotInNullCheck(HintContext c)
    {
        foreach (var x in Conditions(c))
            if (x is { Negated: true, Operator: "IN", Value: { Kind: OperandKind.List, HasNull: true } })
                yield return new Hint(
                    $"NOT IN with a NULL among its values on \"{x.Column.Name}\" is never true, so the query returns no rows.",
                    x.Column.Table, x.Column.Name,
                    new HintFix("drop-null", $"Leave NULL out of the list; to leave out the rows without a value too, add \"{x.Column.Name}\" IS NOT NULL."));
    }

    private static IEnumerable<Hint> LongInListCheck(HintContext c)
    {
        foreach (var x in Conditions(c))
            if (x.Value is { Kind: OperandKind.List, Count: >= LongList and < HugeList } list)
                yield return new Hint(
                    $"IN with {Count(list.Count)} values on \"{x.Column.Name}\": each value is its own lookup, and every new length is a new SQL text for the database to plan.",
                    x.Column.Table, x.Column.Name);
    }

    private static IEnumerable<Hint> HugeInListCheck(HintContext c)
    {
        foreach (var x in Conditions(c))
        {
            var size = x.Value.Kind switch
            {
                OperandKind.List => x.Value.Count,
                OperandKind.Array => c.Query.ListSizes.GetValueOrDefault(x.Value.Text),
                _ => 0,
            };
            if (size < HugeList)
                continue;
            var how = x.Value.Kind == OperandKind.Array ? $"{x.Operator} with an array of {Count(size)} values" : $"IN with {Count(size)} values";
            yield return new Hint(
                $"{how} on \"{x.Column.Name}\": lists this long usually come from loading a relation for many parent rows, and they grow with the data.",
                x.Column.Table, x.Column.Name,
                new HintFix("join-strategy", "Let the database join: Include the relation, or filter with a subquery instead of sending the keys back."));
        }
    }

    private static IEnumerable<Hint> ManyRowsCheck(HintContext c)
    {
        var main = c.Sql.Main;
        if (c.Sql.Kind != SqlQueryKind.Select || main.Limit is not null || c.Query.Outcome != Storage.QueryOutcome.Completed)
            yield break;
        if (c.Query.Rows is not { } rows)
        {
            // Other providers' readers never tell, nor EF Core's own copy, and a SELECT from no table returns no list.
            if (c.Query.Buffered || main.Tables.Length == 0 || HintAnalyzer.Engine(c.Query.Provider) != "postgres")
                yield break;
            yield return new Hint("Its rows were not counted, since the app did not read them all, so whether it returns too many could not be checked.", One(main), Unchecked: true);
        }
        // When collections multiply, that is the cause to fix first: Take() would cut entities, not combinations.
        else if (rows >= ManyRows && SideBySide(c).IsEmpty)
            yield return new Hint(
                $"Returned {Count(rows)} rows with no limit: if the page shows fewer, Take() or keyset paging reads only those.",
                One(main),
                Fix: new HintFix("paginate", "Read one page at a time.", KeyOf(c, main) is { } key ? $".OrderBy({key.Letter} => {key.Letter}.{key.Property.Name}).Take(pageSize)" : ".Take(pageSize)"));
    }

    private static IEnumerable<Hint> MultipliedRowsCheck(HintContext c)
    {
        if (SideBySide(c) is not { IsEmpty: false } collections)
            yield break;
        var product = (long)Math.Pow(10, collections.Length);
        var returned = c.Query.Rows is { } rows ? $" This run returned {Count(rows)} {(rows == 1 ? "row" : "rows")}." : "";
        yield return new Hint(
            $"{And(collections)} are joined side by side, so every combination of them is a row: 10 of each come back as {Count(product)} rows, not {Count(10 * collections.Length)}.{returned}",
            Fix: new HintFix(
                "split-query",
                "Load each collection with its own query. Each is one more round trip, and another user's change can land between them.",
                ".AsSplitQuery()"),
            // With few rows it costs nothing yet; it will once the lists grow.
            Severity: c.Query.Rows >= ManyRows ? Warning : Info);
    }

    private static ImmutableArray<string> SideBySide(HintContext c) =>
        c.Sql.Kind == SqlQueryKind.Select && c.Query.Model is { } model ? JoinedCollections.SideBySide(c.Query.Sql, model) : [];

    private static string And(ImmutableArray<string> names) =>
        $"{string.Join(", ", names.SkipLast(1))} and {names[^1]}";

    private static IEnumerable<Hint> WriteEveryRowCheck(HintContext c)
    {
        if (c.Sql.Kind is not (SqlQueryKind.Update or SqlQueryKind.Delete) || c.Sql.Main.Filtered || c.Sql.Main.Tables is not [var table])
            yield break;
        var (verb, method) = c.Sql.Kind == SqlQueryKind.Delete ? ("Deletes", "ExecuteDelete") : ("Updates", "ExecuteUpdate");
        yield return new Hint(
            $"{verb} every row of \"{table}\": an {method} with no Where before it, or SQL without WHERE.",
            table,
            Fix: new HintFix("filter", $"Put a Where before {method} with the rows it is meant for."));
    }

    private static IEnumerable<SqlCondition> Conditions(HintContext c) => c.Sql.Blocks.SelectMany(block => block.Conditions);

    // An OFFSET with its value hidden counts: EF Core sends one only for a Skip, so it pages.
    private static bool Paged(HintContext c, SqlBlock block) =>
        block.Offset is { } offset && (c.Number(offset) is not { } skipped || skipped > 0);

    private static string? One(SqlBlock block) => block.Tables is [var table] ? table : null;

    private static string Count(long n) => n.ToString("N0", CultureInfo.InvariantCulture);

    private static bool Unique(Mapped mapped, IEnumerable<string> columns)
    {
        var set = columns.ToHashSet();
        return mapped.UniqueColumns().Any(unique => unique.IsSubsetOf(set));
    }

    // The single-column key of the block's one table, to write an order with.
    private static (IProperty Property, string Letter)? KeyOf(HintContext c, SqlBlock block) =>
        block.Tables is [var table] && c.Table(table) is { } mapped && mapped.Entity.FindPrimaryKey() is { Properties: [var key] }
            ? (key, N1Advisor.Letter(mapped.Entity))
            : null;

    private static HintFix Keyset(HintContext c, SqlBlock block) =>
        new("keyset", "Page from the last row shown instead: filter past its key and take the next page, which an index on the key reads directly.", KeysetCode(c, block));

    // The page after the last one shown, by the same order plus the key when the order can tie.
    private static string? KeysetCode(HintContext c, SqlBlock block)
    {
        if (block.Tables is not [var table] || c.Table(table) is not { } mapped || block.OrderBy.IsEmpty)
            return null;
        var keys = new List<(IProperty Property, bool Descending)>();
        foreach (var key in block.OrderBy)
        {
            if (key.Column?.Table != table || mapped.Property(key.Column.Name) is not { IsNullable: false } property)
                return null;
            keys.Add((property, key.Descending));
        }
        if (!Unique(mapped, block.OrderBy.Select(key => key.Column!.Name)))
        {
            if (mapped.Entity.FindPrimaryKey() is not { Properties: [var id] } || keys.Any(k => k.Property == id))
                return null;
            keys.Add((id, false));
        }
        if (keys.Count > 2)
            return null;
        var x = N1Advisor.Letter(mapped.Entity);
        string Last(IProperty p) => "last" + p.Name;
        string After((IProperty Property, bool Descending) k)
        {
            var op = k.Descending ? "<" : ">";
            return k.Property.ClrType == typeof(string)
                ? $"string.Compare({x}.{k.Property.Name}, {Last(k.Property)}) {op} 0"
                : $"{x}.{k.Property.Name} {op} {Last(k.Property)}";
        }
        var where = keys is [var only]
            ? After(only)
            : $"{After(keys[0])} || ({x}.{keys[0].Property.Name} == {Last(keys[0].Property)} && {After(keys[1])})";
        var order = string.Concat(keys.Select((k, i) =>
            $".{(i == 0 ? "OrderBy" : "ThenBy")}{(k.Descending ? "Descending" : "")}({x} => {x}.{k.Property.Name})"));
        return $"{c.Set(mapped)}\n    .Where({x} => {where})\n    {order}\n    .Take(pageSize)";
    }

    private static HintFix Trigram(HintContext c, SqlCondition x)
    {
        const string text = "A trigram index finds text anywhere in the column: create it with the pg_trgm extension.";
        if (x.Column.Table is not { } table)
            return new HintFix("trigram", text);
        var name = $"IX_{table}_{x.Column.Name}_trgm";
        var on = x.Wrapper is null ? $"\"{x.Column.Name}\"" : $"({x.Expression})";
        var sql = $"CREATE EXTENSION IF NOT EXISTS pg_trgm;\nCREATE INDEX \"{name}\" ON \"{table}\" USING gin ({on} gin_trgm_ops);";
        var code = x.Wrapper is null && c.Table(table) is { } mapped && mapped.Property(x.Column.Name) is { } property
            ? $"modelBuilder.HasPostgresExtension(\"pg_trgm\");\nmodelBuilder.Entity<{mapped.Entity.ClrType.Name}>()\n    .HasIndex({Letter(mapped)} => {Letter(mapped)}.{property.Name}, \"{name}\")\n    .HasMethod(\"gin\")\n    .HasOperators(\"gin_trgm_ops\");"
            : null;
        return new HintFix("trigram", text, code, sql);
    }

    private static HintFix ExpressionIndex(SqlCondition x)
    {
        const string text = "Compare the bare column, a range of dates rather than a part of one; or index the expression itself.";
        if (x.Column.Table is not { } table)
            return new HintFix("expression-index", text);
        var wrapper = x.Wrapper!.TrimStart(':');
        var sql = $"CREATE INDEX \"IX_{table}_{x.Column.Name}_{wrapper}\" ON \"{table}\" (({x.Expression}));";
        // EF Core's HasIndex takes properties, not expressions: a migration runs this one as SQL.
        var code = $"migrationBuilder.Sql(\"\"\"\n    {sql}\n    \"\"\");";
        return new HintFix("expression-index", text, code, sql);
    }

    private static string? NotExistsCode(HintContext c, SqlCondition x)
    {
        if (c.Table(x.Column.Table) is not { } outer || outer.Property(x.Column.Name) is not { } outerKey
            || x.Value.Selected is not { } selected || c.Table(selected.Table) is not { } inner || inner.Property(selected.Name) is not { } innerKey)
            return null;
        var o = Letter(outer);
        var i = N1Advisor.Letter(inner.Entity, avoid: o);
        return $".Where({o} => !{c.Set(inner)}.Any({i} => {i}.{innerKey.Name} == {o}.{outerKey.Name}))";
    }

    private static string Letter(Mapped mapped) => N1Advisor.Letter(mapped.Entity);
}
