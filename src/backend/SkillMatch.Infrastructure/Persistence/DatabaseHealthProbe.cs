using Microsoft.EntityFrameworkCore;
using SkillMatch.Infrastructure.Health;

namespace SkillMatch.Infrastructure.Persistence;

public interface IDatabaseHealthProbe
{
    Task<DatabaseHealth> CheckAsync(CancellationToken cancellationToken);
}

/// <summary>Cheap database checks: connectivity, pgvector extension version and pending migrations.</summary>
public sealed class DatabaseHealthProbe(SkillMatchDbContext db) : IDatabaseHealthProbe
{
    public async Task<DatabaseHealth> CheckAsync(CancellationToken cancellationToken)
    {
        try
        {
            var vectorVersion = await db.Database
                .SqlQuery<string>($"SELECT extversion AS \"Value\" FROM pg_extension WHERE extname = 'vector'")
                .SingleOrDefaultAsync(cancellationToken);
            var pending = (await db.Database.GetPendingMigrationsAsync(cancellationToken)).Count();
            return new DatabaseHealth(Reachable: true, VectorExtensionVersion: vectorVersion, PendingMigrations: pending, ErrorCategory: null);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is Npgsql.NpgsqlException or InvalidOperationException or TimeoutException)
        {
            // Error category only; never echo connection details.
            return new DatabaseHealth(Reachable: false, VectorExtensionVersion: null, PendingMigrations: null, ErrorCategory: ex.GetType().Name);
        }
    }
}
