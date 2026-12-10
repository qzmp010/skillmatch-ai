using System.Net;
using Microsoft.EntityFrameworkCore;
using Npgsql;
using SkillMatch.Infrastructure.Persistence;

namespace SkillMatch.Infrastructure.Evaluation;

/// <summary>
/// The database an evaluation may run against. Production code can only use <see cref="Production"/>
/// (loopback, port 5433, exactly <c>skillmatch_eval</c>). The constructor is internal: integration tests use it to
/// target <c>skillmatch_test</c> (approved test seam, D87); there is no configuration, environment or CLI switch.
/// </summary>
public sealed class EvaluationDatabaseTarget
{
    public static readonly EvaluationDatabaseTarget Production = new(EvaluationDatabaseGuard.DatabaseName, EvaluationDatabaseGuard.Port);

    internal EvaluationDatabaseTarget(string database, int port)
    {
        Database = database;
        Port = port;
    }

    public string Database { get; }

    public int Port { get; }
}

/// <summary>
/// Evaluation database safety (SM-06, D87). Every evaluation database operation first checks the connection string
/// (loopback host, port, exact name) and then <c>current_database()</c> on the open connection. The ordinary API and
/// CLI commands refuse <c>skillmatch_eval</c> as their application database.
/// </summary>
public static class EvaluationDatabaseGuard
{
    public const string DatabaseName = "skillmatch_eval";
    public const int Port = 5433;

    /// <summary>
    /// The evaluation connection string: the configured development connection with only the database name replaced,
    /// so no additional secret is stored. The result is verified before use.
    /// </summary>
    public static string DeriveConnectionString(string? developmentConnectionString, EvaluationDatabaseTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (string.IsNullOrWhiteSpace(developmentConnectionString))
        {
            throw new EvaluationSafetyException("ConnectionStrings:SkillMatch is not configured (dotnet user-secrets; see README).");
        }

        var builder = new NpgsqlConnectionStringBuilder(developmentConnectionString) { Database = target.Database };
        var result = builder.ConnectionString;
        Verify(result, target);
        return result;
    }

    public static void Verify(string? connectionString, EvaluationDatabaseTarget target)
    {
        ArgumentNullException.ThrowIfNull(target);
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new EvaluationSafetyException("No evaluation connection string. Refusing to run.");
        }

        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        var host = builder.Host ?? string.Empty;
        var loopback = string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
            || (IPAddress.TryParse(host, out var ip) && IPAddress.IsLoopback(ip));
        if (!loopback)
        {
            throw new EvaluationSafetyException($"Evaluation database host '{host}' is not loopback. Refusing to run.");
        }

        if (builder.Port != target.Port)
        {
            throw new EvaluationSafetyException($"Evaluation database port {builder.Port} is not {target.Port}. Refusing to run.");
        }

        if (!string.Equals(builder.Database, target.Database, StringComparison.Ordinal))
        {
            throw new EvaluationSafetyException($"Evaluation database name '{builder.Database}' is not exactly '{target.Database}'. Refusing to run.");
        }
    }

    /// <summary>Checks <c>current_database()</c> on the actual connection.</summary>
    public static async Task VerifyConnectedAsync(SkillMatchDbContext db, EvaluationDatabaseTarget target, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(target);
        var actual = await db.Database.SqlQueryRaw<string>("SELECT current_database() AS \"Value\"").SingleAsync(cancellationToken);
        if (!string.Equals(actual, target.Database, StringComparison.Ordinal))
        {
            throw new EvaluationSafetyException($"Connected database is '{actual}', not '{target.Database}'. Refusing to run.");
        }
    }

    /// <summary>Ordinary API and CLI commands must not use the evaluation database as their application database.</summary>
    public static void RejectForOrdinaryUse(string? connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            return;
        }

        var database = new NpgsqlConnectionStringBuilder(connectionString).Database;
        if (string.Equals(database, DatabaseName, StringComparison.OrdinalIgnoreCase))
        {
            throw new EvaluationSafetyException(
                $"ConnectionStrings:SkillMatch points to the isolated evaluation database '{DatabaseName}'. The application and ordinary CLI commands refuse it; use `skillmatch evaluate ...` for evaluation.");
        }
    }
}

public sealed class EvaluationSafetyException(string message) : Exception(message);
