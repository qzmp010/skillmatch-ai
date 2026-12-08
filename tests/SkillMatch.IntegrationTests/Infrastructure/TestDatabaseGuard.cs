using System.Net;
using Npgsql;

namespace SkillMatch.IntegrationTests.Infrastructure;

/// <summary>
/// Integration DB guard (TEST_PLAN): before any schema change or cleanup, the connection must target
/// a loopback host, port 5433 and exactly the <c>skillmatch_test</c> database. Otherwise tests refuse to run.
/// </summary>
public static class TestDatabaseGuard
{
    public const string RequiredDatabase = "skillmatch_test";
    public const int RequiredPort = 5433;

    public static void Verify(string? connectionString)
    {
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException(
                "ConnectionStrings:SkillMatchTest is not configured (dotnet user-secrets; see README). Refusing to run.");
        }

        var builder = new NpgsqlConnectionStringBuilder(connectionString);
        var host = builder.Host ?? string.Empty;
        var isLoopback = string.Equals(host, "localhost", StringComparison.OrdinalIgnoreCase)
            || (IPAddress.TryParse(host, out var ip) && IPAddress.IsLoopback(ip));

        if (!isLoopback)
        {
            throw new InvalidOperationException($"Test database host '{host}' is not loopback. Refusing to run.");
        }

        if (builder.Port != RequiredPort)
        {
            throw new InvalidOperationException($"Test database port {builder.Port} is not {RequiredPort}. Refusing to run.");
        }

        if (!string.Equals(builder.Database, RequiredDatabase, StringComparison.Ordinal))
        {
            throw new InvalidOperationException(
                $"Test database name '{builder.Database}' is not exactly '{RequiredDatabase}'. Refusing to run.");
        }
    }
}
