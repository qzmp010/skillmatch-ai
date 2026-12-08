using Microsoft.EntityFrameworkCore;
using SkillMatch.Infrastructure.Seeding;
using SkillMatch.IntegrationTests.Infrastructure;
using static SkillMatch.IntegrationTests.Infrastructure.DomainTestSupport;

namespace SkillMatch.IntegrationTests.Domain;

[Collection(TestDatabaseDefinition.Name)]
public sealed class SeedAndVerifyTests(TestDatabase database)
{
    [Fact]
    public async Task Seed_is_idempotent_reproducible_and_matches_the_dataset()
    {
        var ct = TestContext.Current.CancellationToken;
        await ResetDomainTablesAsync(database, ct);
        var dataset = LoadDataset();

        await using (var db = database.CreateAppContext())
        {
            var first = await new SeedService(db, TimeProvider.System).SeedAsync(dataset, dryRun: false, ct);
            Assert.Equal(80, first.Employees.Inserted);
            Assert.Equal(15, first.Projects.Inserted);
            Assert.Equal(dataset.Skills.Count, first.Skills.Inserted);
            Assert.Empty(first.Skipped);
        }

        await using (var db = database.CreateAppContext())
        {
            var second = await new SeedService(db, TimeProvider.System).SeedAsync(dataset, dryRun: false, ct);
            Assert.Equal(new SeedCounts(0, 80, 0), second.Employees);
            Assert.Equal(new SeedCounts(0, 15, 0), second.Projects);
            Assert.Equal(0, second.Skills.Inserted + second.Aliases.Inserted);
        }

        await using (var db = database.CreateAppContext())
        {
            Assert.Equal(80, await db.Employees.CountAsync(ct));
            Assert.Equal(15, await db.Projects.CountAsync(ct));
            Assert.Equal(dataset.Employees.Select(e => e.Id).Order(), (await db.Employees.Select(e => e.Id).ToListAsync(ct)).Order());
            var report = await new DatasetVerifier(db).VerifyAsync(dataset, ct);
            Assert.True(report.Matches, string.Join("; ", report.Divergences.Select(d => $"{d.Key}:{d.Problem}")));
        }
    }

    [Fact]
    public async Task Dry_run_writes_nothing()
    {
        var ct = TestContext.Current.CancellationToken;
        await ResetDomainTablesAsync(database, ct);
        await using var db = database.CreateAppContext();
        var report = await new SeedService(db, TimeProvider.System).SeedAsync(LoadDataset(), dryRun: true, ct);
        Assert.Equal(80, report.Employees.Inserted);
        Assert.Equal(0, await db.Employees.CountAsync(ct));
        Assert.Equal(0, await db.Skills.CountAsync(ct));
    }

    [Fact]
    public async Task Local_edits_are_never_overwritten_and_verification_reports_divergence()
    {
        var ct = TestContext.Current.CancellationToken;
        await ResetDomainTablesAsync(database, ct);
        var dataset = LoadDataset();
        var edited = dataset.Employees[0];
        var archived = dataset.Projects[0];
        await using (var db = database.CreateAppContext())
        {
            await new SeedService(db, TimeProvider.System).SeedAsync(dataset, false, ct);
        }

        await using (var db = database.CreateAppContext())
        {
            var e = await db.Employees.SingleAsync(x => x.Id == edited.Id, ct);
            e.Summary = "Locally edited summary.";
            var p = await db.Projects.SingleAsync(x => x.Id == archived.Id, ct);
            p.ArchivedAt = DateTimeOffset.UtcNow;
            db.Employees.Add(new SkillMatch.Core.Domain.Employee { Id = Guid.NewGuid(), DisplayName = "Extra", Title = "T", Availability = "Unknown" });
            await db.SaveChangesAsync(ct);
        }

        await using (var db = database.CreateAppContext())
        {
            var report = await new SeedService(db, TimeProvider.System).SeedAsync(dataset, false, ct);
            Assert.Equal(new SeedCounts(0, 79, 1), report.Employees);
            Assert.Equal(new SeedCounts(0, 14, 1), report.Projects);
            Assert.Contains(report.Skipped, s => s.Contains(edited.Key, StringComparison.Ordinal));
        }

        await using (var db = database.CreateAppContext())
        {
            Assert.Equal("Locally edited summary.", (await db.Employees.SingleAsync(x => x.Id == edited.Id, ct)).Summary);
            Assert.NotNull((await db.Projects.SingleAsync(x => x.Id == archived.Id, ct)).ArchivedAt);

            var verify = await new DatasetVerifier(db).VerifyAsync(dataset, ct);
            Assert.False(verify.Matches);
            Assert.Contains(verify.Divergences, d => d.Key == edited.Key && d.Problem == "modified");
            Assert.Contains(verify.Divergences, d => d.Key == archived.Key && d.Problem == "archived");
            Assert.Equal(1, verify.ExtraActiveEmployees);
        }
    }

    [Fact]
    public async Task Seed_refuses_catalog_conflicts_without_writing_anything()
    {
        var ct = TestContext.Current.CancellationToken;
        await ResetDomainTablesAsync(database, ct);
        await using (var db = database.CreateAppContext())
        {
            // A locally created skill whose name collides with a dataset skill but has a different ID.
            db.Skills.Add(new SkillMatch.Core.Domain.Skill { Id = Guid.NewGuid(), CanonicalName = "Kubernetes", NormalizedName = "kubernetes" });
            await db.SaveChangesAsync(ct);
        }

        await using (var db = database.CreateAppContext())
        {
            await Assert.ThrowsAsync<SeedException>(() => new SeedService(db, TimeProvider.System).SeedAsync(LoadDataset(), false, ct));
        }

        await using var check = database.CreateAppContext();
        Assert.Equal(1, await check.Skills.CountAsync(ct));
        Assert.Equal(0, await check.Employees.CountAsync(ct));
    }
}
