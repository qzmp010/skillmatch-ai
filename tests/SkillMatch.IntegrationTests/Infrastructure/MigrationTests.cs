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
        Assert.Contains(applied, m => m.EndsWith("_Sm02DomainSchema", StringComparison.Ordinal));
        Assert.Equal("skillmatch_test", db.Database.GetDbConnection().Database);
    }

    [Fact]
    public async Task Sm02_tables_exist_and_removed_evaluation_tables_do_not()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var db = database.CreateAppContext();
        var tables = await db.Database
            .SqlQuery<string>($"SELECT table_name AS \"Value\" FROM information_schema.tables WHERE table_schema = 'public'")
            .ToListAsync(ct);

        foreach (var expected in new[] { "employees", "skills", "skill_aliases", "employee_skills", "employee_certifications", "projects", "project_skills" })
        {
            Assert.Contains(expected, tables);
        }

        // D15: labels and runs are versioned files, not tables.
        Assert.DoesNotContain("relevance_labels", tables);
        Assert.DoesNotContain("evaluation_runs", tables);
    }
}
