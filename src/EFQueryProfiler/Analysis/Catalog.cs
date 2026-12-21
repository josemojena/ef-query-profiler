using System.Collections.Immutable;
using System.Data.Common;
using System.Text.Json.Serialization;

namespace EFQueryProfiler.Analysis;

/// <summary>How text compares: a PostgreSQL collation, with the provider and locale it sorts by.</summary>
/// <param name="Provider">libc, icu or builtin; for the default collation, the database's own.</param>
internal sealed record Collation(string Name, string? Provider = null, string? Locale = null)
{
    /// <summary>Sorts by a language's rules: ICU, or libc in a locale other than C and POSIX. Builtin sorts by code point.</summary>
    [JsonIgnore]
    public bool ByLanguage => Provider == "icu" || (Provider == "libc" && Locale is not null and not ("C" or "POSIX"));
}

internal sealed record CatalogColumn(string Name, string Type, bool Nullable, Collation? Collation = null);

/// <param name="Columns">Key parts in order: a column's name, or an expression's text.</param>
/// <param name="Include">Columns stored without being part of the key (INCLUDE).</param>
/// <param name="Expression">Some key part is an expression, such as lower("Email").</param>
/// <param name="Where">The condition of a partial index.</param>
/// <param name="Parts">Each key part as PostgreSQL writes it, with direction, collation and operator class: two indexes are the same only when these are.</param>
/// <param name="Valid">False for an index PostgreSQL could not finish building: kept, and never used.</param>
internal sealed record CatalogIndex(
    string Name,
    ImmutableArray<string> Columns,
    bool Unique,
    bool Primary,
    bool Expression,
    string Method,
    ImmutableArray<string> Parts,
    ImmutableArray<string> OperatorClasses,
    ImmutableArray<Collation?> Collations,
    ImmutableArray<string>? Include = null,
    string? Where = null,
    bool Valid = true)
{
    /// <summary>Keeps its rows in key order, so it finds rows by =, by a range, or gives them sorted.</summary>
    [JsonIgnore]
    public bool Ordered => Valid && !Expression && Where is null && Method == "btree";
}

internal sealed record CatalogForeignKey(string Name, ImmutableArray<string> Columns, KeyTarget References);

/// <summary>The table and columns a foreign key points to.</summary>
internal sealed record KeyTarget(string Table, ImmutableArray<string> Columns);

/// <summary>Extended statistics: columns the planner knows to be related (CREATE STATISTICS).</summary>
internal sealed record ExtendedStatistics(string Name, ImmutableArray<string> Columns);

/// <param name="Rows">PostgreSQL's estimate of its rows; null when it has none.</param>
/// <param name="Analyzed">It has statistics to plan with.</param>
/// <param name="Modified">Rows changed since its statistics were last gathered.</param>
/// <param name="AnalyzeAfter">The changes after which autovacuum gathers them again.</param>
internal sealed record CatalogTable(
    string Schema,
    string Name,
    double? Rows,
    bool Analyzed,
    double? Bytes,
    double? Modified,
    double? AnalyzeAfter,
    ImmutableArray<CatalogColumn> Columns,
    ImmutableArray<CatalogIndex> Indexes,
    ImmutableArray<CatalogForeignKey> ForeignKeys,
    ImmutableArray<ExtendedStatistics> Statistics)
{
    public CatalogColumn? Column(string name) => Columns.FirstOrDefault(c => c.Name == name);
}

/// <summary>What PostgreSQL's own catalog says about a query's tables.</summary>
internal static class PostgresCatalog
{
    private const char Separator = '\u001f';

    // Lists come back joined with the unit separator. pg_stats shows an ANALYZE made in this transaction.
    private const string Tables = """
        SELECT n.nspname, c.relname, c.reltuples::float8, pg_total_relation_size(c.oid)::float8,
          s.n_live_tup::float8, s.n_mod_since_analyze::float8,
          current_setting('autovacuum_analyze_threshold')::float8,
          current_setting('autovacuum_analyze_scale_factor')::float8,
          s.last_analyze IS NOT NULL OR s.last_autoanalyze IS NOT NULL OR EXISTS (
            SELECT 1 FROM pg_stats p WHERE p.schemaname = n.nspname AND p.tablename = c.relname),
          current_schema()
        FROM pg_class c
        JOIN pg_namespace n ON n.oid = c.relnamespace
        LEFT JOIN pg_stat_all_tables s ON s.relid = c.oid
        WHERE c.relkind IN ('r', 'p', 'm') AND c.relname = ANY ($1)
          AND n.nspname NOT IN ('pg_catalog', 'information_schema')
        """;

    // Name, provider (c libc, i ICU, b builtin) and locale, joined with the record separator. The
    // default collation sorts as the database does; datlocprovider exists from PostgreSQL 15, and
    // every database before it uses libc.
    private static string CollationOf(string oid) => $"""
        coalesce((
          SELECT co.collname || E'\x1e' || CASE co.collprovider
            WHEN 'd' THEN coalesce(to_jsonb(d) ->> 'datlocprovider', 'c') || E'\x1e' || d.datcollate
            ELSE co.collprovider::text || E'\x1e' || coalesce(co.collcollate, '') END
          FROM pg_collation co JOIN pg_database d ON d.datname = current_database()
          WHERE co.oid = {oid}), '')
        """;

    private static readonly string Indexes = $"""
        SELECT n.nspname, t.relname, i.relname, ix.indisunique, ix.indisprimary, am.amname,
          pg_get_expr(ix.indpred, ix.indrelid),
          (SELECT string_agg(pg_get_indexdef(ix.indexrelid, k, true), E'\x1f' ORDER BY k)
            FROM generate_series(1, ix.indnkeyatts) k),
          (SELECT string_agg(pg_get_indexdef(ix.indexrelid, k, true), E'\x1f' ORDER BY k)
            FROM generate_series(ix.indnkeyatts + 1, ix.indnatts) k),
          0 = ANY (ix.indkey::int2[]), ix.indisvalid, pg_get_indexdef(ix.indexrelid),
          (SELECT string_agg(o.opcname, E'\x1f' ORDER BY k)
            FROM generate_series(0, ix.indnkeyatts - 1) k JOIN pg_opclass o ON o.oid = ix.indclass[k]),
          (SELECT string_agg({CollationOf("ix.indcollation[k]")}, E'\x1f' ORDER BY k)
            FROM generate_series(0, ix.indnkeyatts - 1) k)
        FROM pg_index ix
        JOIN pg_class i ON i.oid = ix.indexrelid
        JOIN pg_class t ON t.oid = ix.indrelid
        JOIN pg_namespace n ON n.oid = t.relnamespace
        JOIN pg_am am ON am.oid = i.relam
        WHERE t.relname = ANY ($1)
        ORDER BY i.relname
        """;

    private const string ForeignKeys = """
        SELECT n.nspname, t.relname, c.conname,
          (SELECT string_agg(a.attname, E'\x1f' ORDER BY k.position)
            FROM unnest(c.conkey) WITH ORDINALITY k(attnum, position)
            JOIN pg_attribute a ON a.attrelid = c.conrelid AND a.attnum = k.attnum),
          r.relname,
          (SELECT string_agg(a.attname, E'\x1f' ORDER BY k.position)
            FROM unnest(c.confkey) WITH ORDINALITY k(attnum, position)
            JOIN pg_attribute a ON a.attrelid = c.confrelid AND a.attnum = k.attnum)
        FROM pg_constraint c
        JOIN pg_class t ON t.oid = c.conrelid
        JOIN pg_namespace n ON n.oid = t.relnamespace
        JOIN pg_class r ON r.oid = c.confrelid
        WHERE c.contype = 'f' AND t.relname = ANY ($1)
        ORDER BY c.conname
        """;

    private static readonly string Columns = $"""
        SELECT n.nspname, t.relname, a.attname, format_type(a.atttypid, a.atttypmod), NOT a.attnotnull,
          {CollationOf("a.attcollation")}
        FROM pg_attribute a
        JOIN pg_class t ON t.oid = a.attrelid
        JOIN pg_namespace n ON n.oid = t.relnamespace
        WHERE t.relname = ANY ($1) AND a.attnum > 0 AND NOT a.attisdropped
        ORDER BY a.attnum
        """;

    // The definitions, which exist from CREATE STATISTICS on; pg_stats_ext lists them only once analyzed.
    private const string Statistics = """
        SELECT n.nspname, t.relname, s.stxname,
          (SELECT string_agg(a.attname, E'\x1f' ORDER BY k.position)
            FROM unnest(s.stxkeys::int2[]) WITH ORDINALITY k(attnum, position)
            JOIN pg_attribute a ON a.attrelid = s.stxrelid AND a.attnum = k.attnum)
        FROM pg_statistic_ext s
        JOIN pg_class t ON t.oid = s.stxrelid
        JOIN pg_namespace n ON n.oid = t.relnamespace
        WHERE t.relname = ANY ($1)
        """;

    /// <summary>The named tables as the catalog has them; a name it does not have is left out.</summary>
    /// <param name="names">Table names, in the schema of the search path or any other.</param>
    public static async Task<ImmutableArray<CatalogTable>> ReadAsync(
        DbConnection connection, DbTransaction? transaction, IEnumerable<string> names, CancellationToken cancellationToken)
    {
        string[] asked = [.. names.Distinct(StringComparer.Ordinal)];
        if (asked.Length == 0)
            return [];
        // One at a time: a connection runs one command at once.
        var tables = await RowsAsync(Tables);
        var indexes = await RowsAsync(Indexes);
        var keys = await RowsAsync(ForeignKeys);
        var columns = await RowsAsync(Columns);
        var statistics = await RowsAsync(Statistics);

        var current = tables.Count > 0 ? tables[0][9] as string : null;
        var found = tables.Select(row =>
        {
            bool Of(object?[] other) => Equals(other[0], row[0]) && Equals(other[1], row[1]);
            var estimate = Number(row[2]);
            var rows = estimate >= 0 ? estimate : Number(row[4]);
            // Autovacuum analyzes a table again once threshold + scale factor × rows of it changed.
            var after = Number(row[6]) is { } threshold && Number(row[7]) is { } scale ? threshold + scale * Math.Max(estimate ?? 0, 0) : (double?)null;
            return new CatalogTable(
                (string)row[0]!,
                (string)row[1]!,
                rows,
                row[8] is true,
                Number(row[3]),
                Number(row[5]),
                after,
                [.. columns.Where(Of).Select(c => new CatalogColumn((string)c[2]!, (string)c[3]!, c[4] is true, ReadCollation(c[5])))],
                [.. indexes.Where(Of).Select(Index)],
                [.. keys.Where(Of).Select(k => new CatalogForeignKey((string)k[2]!, Split(k[3]), new KeyTarget((string)k[4]!, Split(k[5]))))],
                [.. statistics.Where(Of).Select(s => new ExtendedStatistics((string)s[2]!, Split(s[3])))]);
        }).ToList();

        // A name in the search path's schema wins over the same name in another.
        return
        [
            .. asked.Select(name =>
                found.FirstOrDefault(t => t.Name == name && t.Schema == current) ?? found.FirstOrDefault(t => t.Name == name))
            .OfType<CatalogTable>(),
        ];

        async Task<List<object?[]>> RowsAsync(string sql)
        {
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = sql;
            var parameter = command.CreateParameter();
            parameter.Value = asked;
            command.Parameters.Add(parameter);
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            var rows = new List<object?[]>();
            while (await reader.ReadAsync(cancellationToken))
            {
                var row = new object?[reader.FieldCount];
                for (var i = 0; i < row.Length; i++)
                    row[i] = reader.IsDBNull(i) ? null : reader.GetValue(i);
                rows.Add(row);
            }
            return rows;
        }
    }

    private static CatalogIndex Index(object?[] row)
    {
        var include = Split(row[8]);
        return new CatalogIndex(
            (string)row[2]!,
            [.. Split(row[7]).Select(Unquote)],
            row[3] is true,
            row[4] is true,
            row[9] is true,
            (string)row[5]!,
            KeyParts((string)row[11]!),
            Split(row[12]),
            row[13] is string collations ? [.. collations.Split(Separator).Select(ReadCollation)] : [],
            include.IsEmpty ? null : [.. include.Select(Unquote)],
            row[6] as string,
            row[10] is not false);
    }

    /// <summary>The key parts of CREATE INDEX … USING method (a, b DESC, c text_pattern_ops) …, as written.</summary>
    public static ImmutableArray<string> KeyParts(string definition)
    {
        var start = definition.IndexOf(" USING ", StringComparison.Ordinal);
        var open = start < 0 ? -1 : definition.IndexOf('(', start);
        if (open < 0)
            return [];
        var parts = ImmutableArray.CreateBuilder<string>();
        var depth = 0;
        var from = open + 1;
        for (var i = open; i < definition.Length; i++)
        {
            var c = definition[i];
            if (c == '(')
                depth++;
            else if (c == ')' && --depth == 0)
            {
                parts.Add(definition[from..i].Trim());
                break;
            }
            else if (c == ',' && depth == 1)
            {
                parts.Add(definition[from..i].Trim());
                from = i + 1;
            }
        }
        return parts.ToImmutable();
    }

    private static Collation? ReadCollation(object? value)
    {
        if (value is not string { Length: > 0 } text)
            return null;
        var parts = text.Split('\u001e');
        var provider = parts.ElementAtOrDefault(1) switch { "c" => "libc", "i" => "icu", "b" => "builtin", _ => null };
        return new Collation(parts[0], provider, parts.ElementAtOrDefault(2) is { Length: > 0 } locale ? locale : null);
    }

    private static ImmutableArray<string> Split(object? value) =>
        value is string { Length: > 0 } text ? [.. text.Split(Separator)] : [];

    private static double? Number(object? value) => value is null ? null : Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture);

    // A column name as pg_get_indexdef prints it, "UserId", without its quotes.
    private static string Unquote(string part) =>
        part.Length >= 2 && part[0] == '"' && part[^1] == '"' && !part[1..^1].Replace("\"\"", "", StringComparison.Ordinal).Contains('"')
            ? part[1..^1].Replace("\"\"", "\"", StringComparison.Ordinal)
            : part;
}
