using Microsoft.EntityFrameworkCore;
using SkillMatch.Core.Dataset;
using SkillMatch.Core.Domain;
using SkillMatch.Core.Skills;
using SkillMatch.Infrastructure.Catalog;
using SkillMatch.Infrastructure.Persistence;

namespace SkillMatch.Infrastructure.Seeding;

public sealed record SeedCounts(int Inserted, int Unchanged, int SkippedModified);

public sealed record SeedReport(
    string DatasetVersion,
    string DatasetSha256,
    bool DryRun,
    SeedCounts Skills,
    SeedCounts Aliases,
    SeedCounts Employees,
    SeedCounts Projects,
    IReadOnlyList<string> Skipped);

public sealed class SeedException(string message) : Exception(message);

/// <summary>
/// Idempotent, non-destructive seed of the synthetic dataset (ARCHITECTURE "Persistence and startup").
/// Rows are matched by stable ID: missing rows are inserted, identical rows are left alone, and rows that
/// exist but differ (local edits, archives) are <b>skipped and reported, never overwritten</b>. Everything
/// runs in one transaction under the catalog lock; a dataset problem or catalog conflict writes nothing.
/// </summary>
public sealed class SeedService(SkillMatchDbContext db, TimeProvider time)
{
    public Task<SeedReport> SeedAsync(SyntheticDataset dataset, bool dryRun, CancellationToken cancellationToken) =>
        SeedAsync(dataset, dryRun, requireCanonicalSize: true, cancellationToken);

    /// <summary>Test seam (D87): seeds an independent fixture dataset of any size. Not reachable from the CLI or API.</summary>
    internal async Task<SeedReport> SeedAsync(SyntheticDataset dataset, bool dryRun, bool requireCanonicalSize, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(dataset);
        var problems = DatasetValidator.Validate(dataset, time.GetUtcNow().Year, requireCanonicalSize);
        if (problems.Count > 0)
        {
            throw new SeedException("Dataset validation failed; nothing was written:\n- " + string.Join("\n- ", problems));
        }

        var skipped = new List<string>();
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
        await CatalogLock.AcquireAsync(db, cancellationToken);

        var skills = await SeedSkillsAsync(dataset, skipped, cancellationToken);
        var aliases = await SeedAliasesAsync(dataset, skipped, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);
        var employees = await SeedEmployeesAsync(dataset, skipped, cancellationToken);
        var projects = await SeedProjectsAsync(dataset, skipped, cancellationToken);
        await db.SaveChangesAsync(cancellationToken);

        if (dryRun)
        {
            await tx.RollbackAsync(cancellationToken);
        }
        else
        {
            await tx.CommitAsync(cancellationToken);
        }

        db.ChangeTracker.Clear();
        return new SeedReport(dataset.Version, dataset.Sha256, dryRun, skills, aliases, employees, projects, skipped);
    }

    public static Guid AliasId(DatasetSkill skill, string alias) =>
        DeterministicGuid.Create(SyntheticDataset.IdNamespace, $"{skill.Key}/alias/{SkillNameNormalizer.Normalize(alias)}");

    public static Guid CertificationId(DatasetEmployee employee, int index) =>
        DeterministicGuid.Create(SyntheticDataset.IdNamespace, $"{employee.Key}/certification/{index}");

    private async Task<SeedCounts> SeedSkillsAsync(SyntheticDataset dataset, List<string> skipped, CancellationToken ct)
    {
        int inserted = 0, unchanged = 0, modified = 0;
        var existing = await db.Skills.ToDictionaryAsync(s => s.Id, ct);
        var byName = existing.Values.ToDictionary(s => s.NormalizedName, StringComparer.Ordinal);
        var aliasNames = await db.SkillAliases.Select(a => a.NormalizedAlias).ToListAsync(ct);
        foreach (var s in dataset.Skills)
        {
            var normalized = SkillNameNormalizer.Normalize(s.Name);
            if (existing.TryGetValue(s.Id, out var row))
            {
                if (row.CanonicalName == s.Name && row.Category == s.Category)
                {
                    unchanged++;
                }
                else
                {
                    modified++;
                    skipped.Add($"skill {s.Key}: locally modified — not overwritten");
                }

                continue;
            }

            if (byName.TryGetValue(normalized, out var clash) || aliasNames.Contains(normalized, StringComparer.Ordinal))
            {
                throw new SeedException($"Dataset skill '{s.Name}' ({s.Key}) collides with an existing local catalog entry{(clash is null ? string.Empty : $" '{clash.CanonicalName}'")}. Nothing was written. Resolve the local skill first.");
            }

            db.Skills.Add(new Skill { Id = s.Id, CanonicalName = s.Name, NormalizedName = normalized, Category = s.Category });
            inserted++;
        }

        return new SeedCounts(inserted, unchanged, modified);
    }

    private async Task<SeedCounts> SeedAliasesAsync(SyntheticDataset dataset, List<string> skipped, CancellationToken ct)
    {
        int inserted = 0, unchanged = 0, modified = 0;
        var existing = await db.SkillAliases.AsNoTracking().ToDictionaryAsync(a => a.Id, ct);
        var taken = (await db.SkillAliases.AsNoTracking().Select(a => a.NormalizedAlias).ToListAsync(ct)).ToHashSet(StringComparer.Ordinal);
        foreach (var name in await db.Skills.AsNoTracking().Select(s => s.NormalizedName).ToListAsync(ct))
        {
            taken.Add(name);
        }

        foreach (var s in dataset.Skills)
        {
            taken.Add(SkillNameNormalizer.Normalize(s.Name));
        }

        foreach (var s in dataset.Skills)
        {
            foreach (var alias in s.Aliases ?? [])
            {
                var id = AliasId(s, alias);
                var normalized = SkillNameNormalizer.Normalize(alias);
                if (existing.TryGetValue(id, out var row))
                {
                    if (row.SkillId == s.Id && row.Alias == alias)
                    {
                        unchanged++;
                    }
                    else
                    {
                        modified++;
                        skipped.Add($"alias '{alias}' of {s.Key}: locally modified — not overwritten");
                    }

                    continue;
                }

                if (!taken.Add(normalized))
                {
                    throw new SeedException($"Dataset alias '{alias}' of '{s.Name}' collides with an existing local catalog entry. Nothing was written.");
                }

                db.SkillAliases.Add(new SkillAlias { Id = id, SkillId = s.Id, Alias = alias, NormalizedAlias = normalized });
                inserted++;
            }
        }

        return new SeedCounts(inserted, unchanged, modified);
    }

    private async Task<SeedCounts> SeedEmployeesAsync(SyntheticDataset dataset, List<string> skipped, CancellationToken ct)
    {
        int inserted = 0, unchanged = 0, modified = 0;
        var ids = dataset.Employees.Select(e => e.Id).ToList();
        var existing = await db.Employees.AsNoTracking().Where(e => ids.Contains(e.Id))
            .Include(e => e.Skills).Include(e => e.Certifications).AsSplitQuery()
            .ToDictionaryAsync(e => e.Id, ct);
        foreach (var e in dataset.Employees)
        {
            var input = InputNormalizer.Employee(dataset.ToEmployeeInput(e));
            if (existing.TryGetValue(e.Id, out var row))
            {
                if (RecordFingerprint.Employee(EntityMapping.ToInput(row), row.ArchivedAt is not null) == RecordFingerprint.Employee(input, archived: false))
                {
                    unchanged++;
                }
                else
                {
                    modified++;
                    skipped.Add($"employee {e.Key}: locally modified or archived — not overwritten");
                }

                continue;
            }

            var entity = new Employee { Id = e.Id };
            EntityMapping.Apply(entity, input, i => CertificationId(e, i));
            db.Employees.Add(entity);
            inserted++;
        }

        return new SeedCounts(inserted, unchanged, modified);
    }

    private async Task<SeedCounts> SeedProjectsAsync(SyntheticDataset dataset, List<string> skipped, CancellationToken ct)
    {
        int inserted = 0, unchanged = 0, modified = 0;
        var ids = dataset.Projects.Select(p => p.Id).ToList();
        var existing = await db.Projects.AsNoTracking().Where(p => ids.Contains(p.Id)).Include(p => p.Skills).ToDictionaryAsync(p => p.Id, ct);
        foreach (var p in dataset.Projects)
        {
            var input = InputNormalizer.Project(dataset.ToProjectInput(p));
            if (existing.TryGetValue(p.Id, out var row))
            {
                if (RecordFingerprint.Project(EntityMapping.ToInput(row), row.ArchivedAt is not null) == RecordFingerprint.Project(input, archived: false))
                {
                    unchanged++;
                }
                else
                {
                    modified++;
                    skipped.Add($"project {p.Key}: locally modified or archived — not overwritten");
                }

                continue;
            }

            var entity = new Project { Id = p.Id };
            EntityMapping.Apply(entity, input);
            db.Projects.Add(entity);
            inserted++;
        }

        return new SeedCounts(inserted, unchanged, modified);
    }
}
