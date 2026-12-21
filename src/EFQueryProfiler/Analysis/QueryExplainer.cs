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

/// <summary>An analysis, or why there is none.</summary>
internal readonly record struct Analyzed(QueryAnalysis? Analysis, Refusal? Refusal)
{
    public static implicit operator Analyzed(QueryAnalysis analysis) => new(analysis, null);

    public static implicit operator Analyzed(Refusal refusal) => new(null, refusal);
}

/// <summary>
/// Asks PostgreSQL for the plan of a recorded query, on a connection of its own: a copy of the one
/// the app's DbContext would open, never the app's. Each question runs in a read-only transaction
/// with time limits, and is rolled back. It goes through ADO.NET, not EF Core, so no profile records it.
/// Measuring runs the read for real, and only with <see cref="QueryProfilerOptions.MeasurePlans"/>.
/// </summary>
internal sealed class QueryExplainer(IServiceScopeFactory scopes, IOptions<QueryProfilerOptions> options)
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(15);
    private readonly ConcurrentDictionary<Type, Version> _versions = new();

    public async Task<Analyzed> AnalyzeAsync(QueryRecord query, bool measure, CancellationToken cancellationToken)
    {
        if (query is not { Database: not null, Context: { } contextType })
            return new Refusal("no_database", "The connection that ran this query is not one the profiler can ask.", 409);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(Limit);
        try
        {
            await using var scope = scopes.CreateAsyncScope();
            await using var connection = Connection(scope.ServiceProvider, contextType);
            if (connection is null)
                return new Refusal("no_database", $"No {contextType.Name} could be made to reach its database.", 409);
            await connection.OpenAsync(timeout.Token);
            var version = await VersionAsync(connection, contextType, timeout.Token);
            var sql = HintAnalyzer.Read(query.Sql);
            var choice = !measure ? ExplainStatement.Build(query, version)
                : options.Value.MeasurePlans ? ExplainStatement.Measure(query, version)
                : new NoPlan(NoPlanProblem.NotMeasurable, "Measuring runs the query, and it is off: Explain plan estimates without running it. MeasurePlans turns it on, for a database you can throw away.");
            var (plan, tables) = await InspectAsync(connection, choice.Request, measure, version, sql, timeout.Token);
            ImmutableArray<Finding> findings = sql is null
                ? []
                : [
                    .. HintAnalyzer.Of(query, sql, HintRules.All),
                    .. PlanRules.Findings(new PlanContext(new HintContext(query, sql), plan, tables, version, PlanContext.PreparesStatements(connection.ConnectionString))),
                ];
            return new QueryAnalysis("postgres", Text(version), plan, plan is null ? choice.NoPlan : null, tables, [.. findings.OrderBy(f => f.Severity)]);
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            return new Refusal("database_error", $"The database did not answer within {Limit.TotalSeconds} seconds.", 422);
        }
        catch (DbException exception)
        {
            return new Refusal("database_error", exception.Message, 422);
        }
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

    // The plan, then the catalog of the tables the SQL names and the plan reads, in one read-only
    // transaction. A generic plan comes from a prepared statement, not from EXPLAIN (GENERIC_PLAN):
    // Npgsql binds every $n, and PostgreSQL folds bound values into the plan, so LIKE NULL plans as no rows at all.
    // A measured read runs for real: READ ONLY refuses any write it would make, even from a function.
    private static async Task<(Plan? Plan, ImmutableArray<CatalogTable> Tables)> InspectAsync(
        DbConnection connection, ExplainRequest? request, bool measure, Version version, SqlQuery? sql, CancellationToken cancellationToken)
    {
        var name = $"ef_query_profiler_{Guid.NewGuid():N}";
        var prepared = false;
        try
        {
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            await RunAsync(
                connection, transaction,
                $"SET TRANSACTION READ ONLY; SET LOCAL statement_timeout = '{(measure ? 10 : 5)}s'; SET LOCAL lock_timeout = '1s'"
                + (request?.Generic == true ? "; SET LOCAL plan_cache_mode = force_generic_plan" : ""),
                cancellationToken);
            Plan? plan = null;
            if (request is not null)
            {
                string explain;
                if (request.Generic)
                {
                    await RunAsync(connection, transaction, $"PREPARE {name} AS {request.Sql}", cancellationToken);
                    prepared = true;
                    explain = $"EXPLAIN (FORMAT JSON) EXECUTE {name}({string.Join(", ", Enumerable.Repeat("NULL", request.Unbound))})";
                }
                else
                    explain = measure ? $"EXPLAIN (ANALYZE, BUFFERS, FORMAT JSON) {request.Sql}" : $"EXPLAIN (FORMAT JSON) {request.Sql}";
                await using var command = connection.CreateCommand();
                command.Transaction = transaction;
                command.CommandText = explain;
                var json = Convert.ToString(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture) ?? "[]";
                plan = new Plan("postgres", Text(version), measure, request.Generic, request.Approximate, measure ? PostgresPlan.Timing(json) : null, PostgresPlan.Read(json), json.Trim());
            }
            IEnumerable<string> names =
            [
                .. sql?.Blocks.SelectMany(b => b.Tables) ?? [],
                .. plan?.Steps.SelectMany(s => s.All()).Select(s => s.Relation).OfType<string>() ?? [],
            ];
            ImmutableArray<CatalogTable> tables;
            // A catalog the connection may not read still leaves the plan and the SQL to look at.
            try
            {
                tables = await PostgresCatalog.ReadAsync(connection, transaction, names, cancellationToken);
            }
            catch (DbException)
            {
                tables = [];
            }
            await transaction.RollbackAsync(cancellationToken);
            return (plan, tables);
        }
        finally
        {
            // A prepared statement outlives the rollback, and the connection goes back to the pool.
            if (prepared && connection.State == System.Data.ConnectionState.Open)
                await RunAsync(connection, null, $"DEALLOCATE {name}", CancellationToken.None);
        }
    }

    private static async Task RunAsync(DbConnection connection, DbTransaction? transaction, string sql, CancellationToken cancellationToken)
    {
        await using var command = connection.CreateCommand();
        command.Transaction = transaction;
        command.CommandText = sql;
        await command.ExecuteNonQueryAsync(cancellationToken);
    }

    private static string Text(Version version) => version.Build >= 0 ? version.ToString(3) : version.ToString(2);
}
