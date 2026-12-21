using System.Collections.Concurrent;
using System.Collections.Immutable;
using System.Data.Common;
using System.Globalization;
using EFQueryProfiler.Storage;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;

namespace EFQueryProfiler.Analysis;

/// <summary>A query's plan and findings, in the shape the panel shows.</summary>
/// <param name="Tables">The tables it reads, from the database's catalog.</param>
internal sealed record QueryAnalysis(string Engine, string Version, Plan? Plan, NoPlan? NoPlan, ImmutableArray<object> Tables, ImmutableArray<Finding> Findings);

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
/// </summary>
internal sealed class QueryExplainer(IServiceScopeFactory scopes)
{
    private static readonly TimeSpan Limit = TimeSpan.FromSeconds(10);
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
            var findings = HintAnalyzer.Of(query);
            if (measure)
                return Answer(version, null, new NoPlan(NoPlanProblem.NotMeasurable, "Measuring runs the query, and it is off: Explain plan estimates without running it."), findings);
            var choice = ExplainStatement.Build(query, version);
            if (choice.Request is not { } request)
                return Answer(version, null, choice.NoPlan, findings);
            var json = await ExplainAsync(connection, request, timeout.Token);
            var plan = new Plan("postgres", Text(version), false, request.Generic, request.Approximate, null, PostgresPlan.Read(json), json.Trim());
            return Answer(version, plan, null, findings);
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

    private static QueryAnalysis Answer(Version version, Plan? plan, NoPlan? noPlan, ImmutableArray<Finding> findings) =>
        new("postgres", Text(version), plan, noPlan, [], findings);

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

    // A generic plan comes from a prepared statement, not from EXPLAIN (GENERIC_PLAN): Npgsql binds
    // every $n, and PostgreSQL folds bound values into the plan, so LIKE NULL plans as no rows at all.
    private static async Task<string> ExplainAsync(DbConnection connection, ExplainRequest request, CancellationToken cancellationToken)
    {
        var name = $"ef_query_profiler_{Guid.NewGuid():N}";
        var prepared = false;
        try
        {
            await using var transaction = await connection.BeginTransactionAsync(cancellationToken);
            await RunAsync(
                connection, transaction,
                "SET TRANSACTION READ ONLY; SET LOCAL statement_timeout = '5s'; SET LOCAL lock_timeout = '1s'"
                + (request.Generic ? "; SET LOCAL plan_cache_mode = force_generic_plan" : ""),
                cancellationToken);
            string explain;
            if (request.Generic)
            {
                await RunAsync(connection, transaction, $"PREPARE {name} AS {request.Sql}", cancellationToken);
                prepared = true;
                explain = $"EXPLAIN (FORMAT JSON) EXECUTE {name}({string.Join(", ", Enumerable.Repeat("NULL", request.Unbound))})";
            }
            else
                explain = $"EXPLAIN (FORMAT JSON) {request.Sql}";
            await using var command = connection.CreateCommand();
            command.Transaction = transaction;
            command.CommandText = explain;
            var json = Convert.ToString(await command.ExecuteScalarAsync(cancellationToken), CultureInfo.InvariantCulture) ?? "[]";
            await transaction.RollbackAsync(cancellationToken);
            return json;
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
