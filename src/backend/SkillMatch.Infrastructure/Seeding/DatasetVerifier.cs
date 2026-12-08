using Microsoft.EntityFrameworkCore;
using SkillMatch.Core.Dataset;
using SkillMatch.Infrastructure.Persistence;

namespace SkillMatch.Infrastructure.Seeding;

public sealed record DatasetDivergence(string EntityType, string Key, Guid Id, string Problem);

public sealed record DatasetVerificationReport(
    string DatasetVersion,
    string DatasetSha256,
    int SkillsChecked,
    int EmployeesChecked,
    int ProjectsChecked,
    IReadOnlyList<DatasetDivergence> Divergences,
    int ExtraActiveEmployees,
    int ExtraActiveProjects)
{
    /// <summary>True when every dataset record is present, active and identical, and no extra active records exist.</summary>
    public bool Matches => Divergences.Count == 0 && ExtraActiveEmployees == 0 && ExtraActiveProjects == 0;
}

/// <summary>
/// Compares a database against the canonical dataset by record fingerprint (amended plan A2). Local CRUD
/// edits make the dev database diverge from <c>synthetic-v1</c>; formal evaluation (SM-06) must use this
/// check (or an isolated evaluation database) and refuse to evaluate diverged records with stale labels.
/// Read-only.
/// </summary>
public sealed class DatasetVerifier(SkillMatchDbContext db)
{
    public async Task<DatasetVerificationReport> VerifyAsync(SyntheticDataset dataset, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(dataset);
        var divergences = new List<DatasetDivergence>();

        var skills = await db.Skills.AsNoTracking().ToDictionaryAsync(s => s.Id, cancellationToken);
        foreach (var s in dataset.Skills)
        {
            if (!skills.TryGetValue(s.Id, out var row))
            {
                divergences.Add(new("skill", s.Key, s.Id, "missing"));
            }
            else if (row.CanonicalName != s.Name || row.Category != s.Category)
            {
                divergences.Add(new("skill", s.Key, s.Id, "modified"));
            }
        }

        var employees = await db.Employees.AsNoTracking().Include(e => e.Skills).Include(e => e.Certifications).AsSplitQuery()
            .ToDictionaryAsync(e => e.Id, cancellationToken);
        foreach (var e in dataset.Employees)
        {
            if (!employees.TryGetValue(e.Id, out var row))
            {
                divergences.Add(new("employee", e.Key, e.Id, "missing"));
                continue;
            }

            if (row.ArchivedAt is not null)
            {
                divergences.Add(new("employee", e.Key, e.Id, "archived"));
            }
            else if (RecordFingerprint.Employee(EntityMapping.ToInput(row), false) != RecordFingerprint.Employee(dataset.ToEmployeeInput(e), false))
            {
                divergences.Add(new("employee", e.Key, e.Id, "modified"));
            }
        }

        var projects = await db.Projects.AsNoTracking().Include(p => p.Skills).ToDictionaryAsync(p => p.Id, cancellationToken);
        foreach (var p in dataset.Projects)
        {
            if (!projects.TryGetValue(p.Id, out var row))
            {
                divergences.Add(new("project", p.Key, p.Id, "missing"));
                continue;
            }

            if (row.ArchivedAt is not null)
            {
                divergences.Add(new("project", p.Key, p.Id, "archived"));
            }
            else if (RecordFingerprint.Project(EntityMapping.ToInput(row), false) != RecordFingerprint.Project(dataset.ToProjectInput(p), false))
            {
                divergences.Add(new("project", p.Key, p.Id, "modified"));
            }
        }

        var datasetEmployeeIds = dataset.Employees.Select(e => e.Id).ToHashSet();
        var datasetProjectIds = dataset.Projects.Select(p => p.Id).ToHashSet();
        var extraEmployees = employees.Values.Count(e => e.ArchivedAt is null && !datasetEmployeeIds.Contains(e.Id));
        var extraProjects = projects.Values.Count(p => p.ArchivedAt is null && !datasetProjectIds.Contains(p.Id));

        return new DatasetVerificationReport(
            dataset.Version, dataset.Sha256, dataset.Skills.Count, dataset.Employees.Count, dataset.Projects.Count,
            divergences, extraEmployees, extraProjects);
    }
}
