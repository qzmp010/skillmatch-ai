using Microsoft.EntityFrameworkCore;

namespace SkillMatch.IntegrationTests.Infrastructure;

[Collection(TestDatabaseDefinition.Name)]
public sealed class MigrationTests(TestDatabase database)
{
    [Fact]
    public async Task App_migrations_install_pgvector_and_leave_nothing_pending()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = database.CreateAppContext();

        var version = await db.Database
            .SqlQuery<string>($"SELECT extversion AS \"Value\" FROM pg_extension WHERE extname = 'vector'")
            .SingleOrDefaultAsync(ct);
        var pending = await db.Database.GetPendingMigrationsAsync(ct);
        var applied = await db.Database.GetAppliedMigrationsAsync(ct);

        Assert.False(string.IsNullOrEmpty(version));
        Assert.Empty(pending);
        Assert.Contains(applied, m => m.EndsWith("_InitialVectorExtension", StringComparison.Ordinal));
        Assert.Equal("skillmatch_test", db.Database.GetDbConnection().Database);
    }
}
