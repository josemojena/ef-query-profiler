using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Data.Common;
using System.Globalization;
using EFQueryProfiler.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace EFQueryProfiler.Analysis;

/// <summary>A query's plan and findings, in the shape the panel shows.</summary>
/// <param name="Tables">The tables it reads, from the database's catalog.</param>
internal sealed record QueryAnalysis(string Engine, string Version, Plan? Plan, NoPlan? NoPlan, ImmutableArray<CatalogTable> Tables, ImmutableArray<Finding> Findings);

/// <summary>Why the database could not be asked, with the HTTP status that says it.</summary>
internal sealed record Refusal(string Error, string? Message, int Status);

/// <summary>An answer, or why there is none.</summary>
internal readonly record struct Answer<T>(T? Value, Refusal? Refusal) where T : class
{
    public static implicit operator Answer<T>(T value) => new(value, null);

    public static implicit operator Answer<T>(Refusal refusal) => new(null, refusal);
}

/// <summary>
/// Asks PostgreSQL about a recorded query, on a connection of its own: a copy of the one the app's
/// DbContext would open, never the app's. Each question runs in a transaction with time limits,
/// and is rolled back. It goes through ADO.NET, not EF Core, so no profile records it. Measuring
/// runs the read for real, and only with <see cref="QueryProfilerOptions.MeasurePlans"/>.
/// </summary>
internal sealed class QueryExplainer(IServiceScopeFactory scopes, IOptions<QueryProfilerOptions> options)
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(15);
    private static readonly TimeSpan TrialLimit = TimeSpan.FromSeconds(60);
    private readonly ConcurrentDictionary<Type, Version> _versions = new();

    public Task<Answer<QueryAnalysis>> AnalyzeAsync(QueryRecord query, bool measure, CancellationToken cancellationToken) =>
        AskAsync<QueryAnalysis>(query, Limit, cancellationToken, async (asking, sql) =>
        {
            var choice = !measure ? ExplainStatement.Build(query, asking.Version)
                : options.Value.MeasurePlans ? ExplainStatement.Measure(query, asking.Version)
                : new NoPlan(NoPlanProblem.NotMeasurable, "Measuring runs the query, and it is off: Explain plan estimates without running it. MeasurePlans turns it on, for a database you can throw away.");
            // A measured read runs for real: READ ONLY refuses any write it would make, even from a function.
            await asking.BeginAsync(readOnly: true, measure, choice.Request?.Generic == true, cancellationToken);
            var plan = choice.Request is { } request ? await asking.PlanAsync(request, measure, cancellationToken) : null;
            var tables = await asking.CatalogAsync(sql, plan, cancellationToken);
            return Analysis(query, sql, asking, plan, plan is null ? choice.NoPlan : null, tables);
        });

    /// <summary>
    /// The plan once an index the analysis suggested exists: created in a transaction that is rolled
    /// back, and compared with the plan without it. With measuring on, each side also runs a few times.
    /// </summary>
    public Task<Answer<IndexTrial>> TrialAsync(QueryRecord query, string index, CancellationToken cancellationToken) =>
        AskAsync<IndexTrial>(query, TrialLimit, cancellationToken, async (asking, sql) =>
        {
            var estimate = ExplainStatement.Build(query, asking.Version);
            if (estimate.Request is not { } request)
                return new Refusal("not_explainable", estimate.NoPlan!.Message, 422);
            var measured = options.Value.MeasurePlans ? ExplainStatement.Measure(query, asking.Version) : null as ExplainStatement.Choice?;
            var runs = measured?.Request;

            // A trial creates an index, so its transaction cannot be read-only: it is rolled back instead.
            await asking.BeginAsync(readOnly: false, runs is not null, request.Generic, cancellationToken);
            var before = await asking.PlanAsync(request, measure: false, cancellationToken);
            var tables = await asking.CatalogAsync(sql, before, cancellationToken);
            var fix = Analysis(query, sql, asking, before, null, tables).Findings
                .Select(f => f.Fix)
                .FirstOrDefault(f => f is { Sql: not null } && f.Index == index);
            var trial = IndexTrials.NewName();
            if (fix is null || IndexTrials.Rename(fix.Sql!, trial) is not { } create)
                return new Refusal("no_such_index", $"The analysis of this query does not suggest {index}.", 404);
            var timesBefore = runs is null ? [] : await asking.RunsAsync(runs, cancellationToken);
            var table = tables.FirstOrDefault(t => t.Name == fix.On?.Table);
            var counted = table is null ? null : await asking.CountAsync(table, cancellationToken);

            await asking.RunAsync(create, cancellationToken);
            // Building an index writes the table's row and page count to pg_class in place, and a
            // rollback keeps it. Counted anew, the plan without the index is asked again, so both sides plan with the same count.
            var recounted = table is null ? null : await asking.CountAsync(table, cancellationToken);
            if (recounted != counted)
            {
                await asking.RunAsync($"DROP INDEX \"{table!.Schema}\".\"{trial}\"", cancellationToken);
                before = await asking.PlanAsync(request, measure: false, cancellationToken);
                timesBefore = runs is null ? [] : await asking.RunsAsync(runs, cancellationToken);
                await asking.RunAsync(create, cancellationToken);
            }
            var (bytes, waits) = await asking.BuiltAsync(trial, cancellationToken);
            var after = await asking.PlanAsync(request, measure: false, cancellationToken);
            var timesAfter = runs is null ? [] : await asking.RunsAsync(runs, cancellationToken);
            var used = IndexTrials.Uses(after, trial);
            var rows = recounted?.Rows ?? table?.Rows;
            bool? serves = null;
            // Below this size the planner rightly reads every row: asked to avoid that, does the index serve?
            if (!used && rows < PlanRules.SmallTable)
            {
                await asking.RunAsync("SET LOCAL enable_seqscan = off", cancellationToken);
                serves = IndexTrials.Serves(await asking.PlanAsync(request, measure: false, cancellationToken), trial);
            }
            var writes = table is null ? null : await asking.WritesAsync(table, cancellationToken);
            await asking.RollbackAsync(cancellationToken);

            return new IndexTrial(
                index,
                query.Sql,
                fix.Sql!,
                used,
                serves,
                waits ? IndexTrials.UnusableInTrial : null,
                before.Steps.FirstOrDefault()?.Cost,
                after.Steps.FirstOrDefault()?.Cost,
                before,
                IndexTrials.Renamed(after, trial, index),
                runs is null ? null : new TrialRuns(timesBefore, timesAfter),
                runs is null ? measured?.NoPlan?.Message ?? IndexTrials.MeasuringOff : null,
                new IndexUpkeep(bytes, writes, rows, table?.Bytes),
                table,
                recounted != counted ? new Recount(counted?.Rows, recounted!.Rows) : null);
        });

    private async Task<Answer<T>> AskAsync<T>(QueryRecord query, TimeSpan limit, CancellationToken cancellationToken, Func<Asking, SqlQuery?, Task<Answer<T>>> ask)
        where T : class
    {
        if (query is not { Database: not null, Context: { } contextType })
            return new Refusal("no_database", "The connection that ran this query is not one the profiler can ask.", 409);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(limit);
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            var connection = Connection(scope.ServiceProvider, contextType);
            if (connection is null)
                return new Refusal("no_database", $"No {contextType.Name} could be made to reach its database.", 409);
            await using var asking = new Asking(connection);
            await connection.OpenAsync(timeout.Token);
            asking.Version = await VersionAsync(connection, contextType, timeout.Token);
            return await ask(asking, HintAnalyzer.Read(query.Sql));
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new Refusal("database_error", $"The database did not answer within {limit.TotalSeconds} seconds.", 422);
        }
        catch (DbException exception)
        {
            return new Refusal("database_error", exception.Message, 422);
        }
    }

    private static QueryAnalysis Analysis(QueryRecord query, SqlQuery? sql, Asking asking, Plan? plan, NoPlan? noPlan, ImmutableArray<CatalogTable> tables)
    {
        ImmutableArray<Finding> findings = sql is null
            ? []
            : [
                .. HintAnalyzer.Of(query, sql, HintRules.All),
                .. PlanRules.Findings(new PlanContext(new HintContext(query, sql), plan, tables, asking.Version, PlanContext.PreparesStatements(asking.Connection.ConnectionString))),
            ];
        return new QueryAnalysis("postgres", Text(asking.Version), plan, noPlan, tables, [.. findings.OrderBy(f => f.Severity)]);
    }

    // A new connection with the same settings: the app's own may be open, pooled or mid-transaction.
    private static DbConnection? Connection(IServiceProvider services, Type contextType)
    {
        // A context from the scope goes with it; one from a factory is the caller's to dispose.
        var resolved = services.GetService(contextType) as DbContext;
        using var created = resolved is null ? Created(services, contextType) : null;
        if ((resolved ?? created) is not { } context)
            return null;
        var original = context.Database.GetDbConnection();
        if (original is ICloneable cloneable)
            return (DbConnection)cloneable.Clone();
        var copy = DbProviderFactories.GetFactory(original)?.CreateConnection();
        copy?.ConnectionString = context.Database.GetConnectionString();
        return copy;
    }

    // An app may register only a factory: AddDbContextFactory or AddPooledDbContextFactory.
    private static DbContext? Created(IServiceProvider services, Type contextType)
    {
        var factory = services.GetService(typeof(IDbContextFactory<>).MakeGenericType(contextType));
        return factory?.GetType().GetMethod(nameof(IDbContextFactory<>.CreateDbContext), Type.EmptyTypes)?.Invoke(factory, null) as DbContext;
    }

    private async Task<Version> VersionAsync(DbConnection connection, Type contextType, CancellationToken cancellationToken)
    {
        if (_versions.TryGetValue(contextType, out var known))
            return known;
        await using var command = connection.CreateCommand();
        command.CommandText = "SHOW server_version";
        var answer = Convert.ToString(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture) ?? "";
        var digits = new string([.. answer.TakeWhile(c => char.IsDigit(c) || c == '.')]);
        var version = Version.TryParse(digits.Contains('.') ? digits : digits + ".0", out var parsed) ? parsed : new Version(0, 0);
        return _versions[contextType] = version;
    }

    private static string Text(Version version) => version.Build >= 0 ? version.ToString(3) : version.ToString(2);

    /// <summary>One connection's questions, in one transaction that is always rolled back.</summary>
    private sealed class Asking(DbConnection connection) : IAsyncDisposable
    {
        // How many times each side of a trial runs, after one run that warms the cache.
        private const int Runs = 3;

        private readonly List<string> _prepared = [];
        private DbTransaction? _transaction;

        public DbConnection Connection => connection;
        public Version Version { get; set; } = new(0, 0);

        public async Task BeginAsync(bool readOnly, bool measure, bool generic, CancellationToken cancellationToken)
        {
            _transaction = await connection.BeginTransactionAsync(cancellationToken);
            await RunAsync(
                (readOnly ? "SET TRANSACTION READ ONLY; " : "")
                + $"SET LOCAL statement_timeout = '{(measure ? 10 : 5)}s'; SET LOCAL lock_timeout = '1s'"
                + (generic ? "; SET LOCAL plan_cache_mode = force_generic_plan" : ""),
                cancellationToken);
        }

        // A generic plan comes from a prepared statement, not from EXPLAIN (GENERIC_PLAN): Npgsql
        // binds every $n, and PostgreSQL folds bound values into the plan, so LIKE NULL plans as no rows at all.
        public async Task<Plan> PlanAsync(ExplainRequest request, bool measure, CancellationToken cancellationToken)
        {
            var json = await ExplainAsync(request, measure ? "ANALYZE, BUFFERS, FORMAT JSON" : "FORMAT JSON", cancellationToken);
            return new Plan("postgres", Text(Version), measure, request.Generic, request.Approximate, measure ? PostgresPlan.Timing(json) : null, PostgresPlan.Read(json), json.Trim());
        }

        /// <summary>The execution times of a few runs, after one that warms the cache.</summary>
        public async Task<ImmutableArray<double>> RunsAsync(ExplainRequest request, CancellationToken cancellationToken)
        {
            var times = new List<double>();
            for (var run = 0; run <= Runs; run++)
                if (PostgresPlan.Timing(await ExplainAsync(request, "ANALYZE, FORMAT JSON", cancellationToken))?.ExecutionMs is { } ms && run > 0)
                    times.Add(ms);
            return [.. times];
        }

        public async Task<ImmutableArray<CatalogTable>> CatalogAsync(SqlQuery? sql, Plan? plan, CancellationToken cancellationToken)
        {
            IEnumerable<string> names =
            [
                .. sql?.Blocks.SelectMany(b => b.Tables) ?? [],
                .. plan?.Steps.SelectMany(s => s.All()).Select(s => s.Relation).OfType<string>() ?? [],
            ];
            // A catalog the connection may not read still leaves the plan and the SQL to look at.
            // A savepoint keeps the transaction usable after it fails.
            await RunAsync("SAVEPOINT catalog", cancellationToken);
            try
            {
                var tables = await PostgresCatalog.ReadAsync(connection, _transaction!, names, cancellationToken);
                await RunAsync("RELEASE SAVEPOINT catalog", cancellationToken);
                return tables;
            }
            catch (DbException)
            {
                await RunAsync("ROLLBACK TO SAVEPOINT catalog", cancellationToken);
                return [];
            }
        }

        /// <summary>
        /// The new index's size, and whether PostgreSQL keeps it from this transaction: the table had
        /// rows that older transactions still see in another version (pg_index.indcheckxmin).
        /// </summary>
        public async Task<(long Bytes, bool Waits)> BuiltAsync(string index, CancellationToken cancellationToken)
        {
            await using var command = Command($"SELECT pg_relation_size(c.oid), i.indcheckxmin FROM pg_class c JOIN pg_index i ON i.indexrelid = c.oid WHERE c.relname = '{index}'");
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            return await reader.ReadAsync(cancellationToken) ? (reader.GetInt64(0), reader.GetBoolean(1)) : (0, false);
        }

        /// <summary>The table's row and page count in pg_class; null rows when it was never counted.</summary>
        public async Task<TableCount?> CountAsync(CatalogTable table, CancellationToken cancellationToken)
        {
            await using var command = Command(
                $"SELECT c.reltuples::float8, c.relpages FROM pg_class c JOIN pg_namespace n ON n.oid = c.relnamespace WHERE n.nspname = {ExplainStatement.Literal(table.Schema)} AND c.relname = {ExplainStatement.Literal(table.Name)}");
            await using var reader = await command.ExecuteReaderAsync(cancellationToken);
            return await reader.ReadAsync(cancellationToken)
                ? new TableCount(reader.GetDouble(0) is var rows and >= 0 ? rows : null, Convert.ToInt64(reader.GetValue(1), CultureInfo.InvariantCulture))
                : null;
        }

        /// <summary>Rows written to the table since its statistics were last reset: each one writes the index too.</summary>
        public async Task<double?> WritesAsync(CatalogTable table, CancellationToken cancellationToken)
        {
            await using var command = Command(
                "SELECT n_tup_ins + n_tup_upd + n_tup_del FROM pg_stat_user_tables WHERE schemaname = "
                + ExplainStatement.Literal(table.Schema) + " AND relname = " + ExplainStatement.Literal(table.Name));
            return await command.ExecuteScalarAsync(cancellationToken) is { } writes and not DBNull ? Convert.ToDouble(writes, CultureInfo.InvariantCulture) : null;
        }

        public async Task RollbackAsync(CancellationToken cancellationToken) => await _transaction!.RollbackAsync(cancellationToken);

        public async Task RunAsync(string sql, CancellationToken cancellationToken)
        {
            await using var command = Command(sql);
            await command.ExecuteNonQueryAsync(cancellationToken);
        }

        public async ValueTask DisposeAsync()
        {
            if (_transaction is not null)
                await _transaction.DisposeAsync();
            // A prepared statement outlives the rollback, and the connection goes back to the pool.
            if (connection.State == System.Data.ConnectionState.Open)
                foreach (var name in _prepared)
                {
                    await using var command = connection.CreateCommand();
                    command.CommandText = $"DEALLOCATE {name}";
                    await command.ExecuteNonQueryAsync(CancellationToken.None);
                }
            await connection.DisposeAsync();
        }

        private async Task<string> ExplainAsync(ExplainRequest request, string explainOptions, CancellationToken cancellationToken)
        {
            string explain;
            if (request.Generic)
            {
                var name = $"ef_query_profiler_{Guid.NewGuid():N}";
                await RunAsync($"PREPARE {name} AS {request.Sql}", cancellationToken);
                _prepared.Add(name);
                explain = $"EXPLAIN ({explainOptions}) EXECUTE {name}({string.Join(", ", Enumerable.Repeat("NULL", request.Unbound))})";
            }
            else
                explain = $"EXPLAIN ({explainOptions}) {request.Sql}";
            await using var command = Command(explain);
            return Convert.ToString(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture) ?? "[]";
        }

        private DbCommand Command(string sql)
        {
            var command = connection.CreateCommand();
            command.Transaction = _transaction;
            command.CommandText = sql;
            return command;
        }
    }
}
