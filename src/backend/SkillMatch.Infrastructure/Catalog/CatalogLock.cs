using Microsoft.EntityFrameworkCore;
using SkillMatch.Infrastructure.Persistence;

namespace SkillMatch.Infrastructure.Catalog;

/// <summary>
/// Serializes skill-catalog mutations. The alias-vs-canonical-name rule spans two tables, so unique indexes
/// alone cannot enforce it; every catalog mutation takes this transaction-scoped PostgreSQL advisory lock
/// before checking for collisions. The lock is released automatically at commit or rollback.
/// </summary>
public static class CatalogLock
{
    /// <summary>Arbitrary constant key reserved for the catalog ("SKLCAT").</summary>
    public const long Key = 0x534B4C434154;

    public static Task AcquireAsync(SkillMatchDbContext db, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        if (db.Database.CurrentTransaction is null)
        {
            throw new InvalidOperationException("The catalog lock must be taken inside a transaction.");
        }

        return db.Database.ExecuteSqlAsync($"SELECT pg_advisory_xact_lock({Key})", cancellationToken);
    }
}
