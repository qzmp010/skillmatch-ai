using Microsoft.EntityFrameworkCore;
using SkillMatch.Core.Dataset;
using SkillMatch.Infrastructure.Persistence;
using SkillMatch.Infrastructure.Seeding;

namespace SkillMatch.Infrastructure.Evaluation;

public sealed record StrictVerificationReport(
    IReadOnlyList<string> Problems,
    int Employees,
    int Projects,
    int Skills,
    int Aliases,
    int EmployeeSkills,
    int Certifications,
    int ProjectSkills,
    int HeldOutProjectVectors)
{
    public bool Passed => Problems.Count == 0;
}

/// <summary>
/// Strict evaluation-database verification (D87). Stricter than <see cref="DatasetVerifier"/>: besides every record
/// fingerprint (fields, employee skills, certifications, project requirements), it requires exactly the dataset's
/// records with nothing extra (archived records included), exactly the canonical skills and aliases, and matching
/// child-row counts. It never repairs anything; it reports. Held-out project vectors are counted for the caller's
/// embedding policy (none may exist before the initial formal run).
/// </summary>
public sealed class StrictDatasetVerifier(SkillMatchDbContext db)
{
    /// <summary>Production verification: always requires the canonical 80/15 size.</summary>
    public Task<StrictVerificationReport> VerifyAsync(SyntheticDataset dataset, IReadOnlyCollection<Guid> heldOutProjectIds, CancellationToken cancellationToken) =>
        VerifyAsync(dataset, heldOutProjectIds, requireCanonicalSize: true, cancellationToken);

    /// <summary>Fixture variant (D87): reachable only from Infrastructure and the test assemblies.</summary>
    internal async Task<StrictVerificationReport> VerifyAsync(SyntheticDataset dataset, IReadOnlyCollection<Guid> heldOutProjectIds, bool requireCanonicalSize, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(dataset);
        ArgumentNullException.ThrowIfNull(heldOutProjectIds);
        var problems = new List<string>();
        if (requireCanonicalSize && (dataset.Employees.Count != SyntheticDataset.ExpectedEmployees || dataset.Projects.Count != SyntheticDataset.ExpectedProjects))
        {
            problems.Add($"Dataset is not canonical size ({dataset.Employees.Count} employees, {dataset.Projects.Count} projects).");
        }

        var report = await new DatasetVerifier(db).VerifyAsync(dataset, cancellationToken);
        problems.AddRange(report.Divergences.Select(d => $"{d.EntityType} {d.Key} ({d.Id:D}): {d.Problem}"));

        var employeeIds = await db.Employees.AsNoTracking().Select(e => e.Id).ToListAsync(cancellationToken);
        var projectIds = await db.Projects.AsNoTracking().Select(p => p.Id).ToListAsync(cancellationToken);
        var skillIds = await db.Skills.AsNoTracking().Select(s => s.Id).ToListAsync(cancellationToken);
        var aliases = await db.SkillAliases.AsNoTracking().Select(a => new { a.SkillId, a.Alias }).ToListAsync(cancellationToken);
        var employeeSkills = await db.EmployeeSkills.CountAsync(cancellationToken);
        var certifications = await db.EmployeeCertifications.CountAsync(cancellationToken);
        var projectSkills = await db.ProjectSkills.CountAsync(cancellationToken);
        var heldOutVectors = await db.ProjectEmbeddings.AsNoTracking().CountAsync(e => heldOutProjectIds.Contains(e.ProjectId), cancellationToken);

        CompareSets(problems, "employee", dataset.Employees.Select(e => e.Id), employeeIds);
        CompareSets(problems, "project", dataset.Projects.Select(p => p.Id), projectIds);
        CompareSets(problems, "skill", dataset.Skills.Select(s => s.Id), skillIds);

        var expectedAliases = dataset.Skills.SelectMany(s => (s.Aliases ?? []).Select(a => $"{s.Id:D}|{a}")).ToHashSet(StringComparer.Ordinal);
        var actualAliases = aliases.Select(a => $"{a.SkillId:D}|{a.Alias}").ToHashSet(StringComparer.Ordinal);
        foreach (var missing in expectedAliases.Except(actualAliases).Order(StringComparer.Ordinal))
        {
            problems.Add($"alias missing: {missing}");
        }

        foreach (var extra in actualAliases.Except(expectedAliases).Order(StringComparer.Ordinal))
        {
            problems.Add($"alias not in the canonical taxonomy: {extra}");
        }

        Count(problems, "employee skills", dataset.Employees.Sum(e => e.Skills.Count), employeeSkills);
        Count(problems, "employee certifications", dataset.Employees.Sum(e => e.Certifications?.Count ?? 0), certifications);
        Count(problems, "project skills", dataset.Projects.Sum(p => p.Required.Count + p.Preferred.Count), projectSkills);

        return new StrictVerificationReport(problems, employeeIds.Count, projectIds.Count, skillIds.Count, aliases.Count,
            employeeSkills, certifications, projectSkills, heldOutVectors);
    }

    private static void CompareSets(List<string> problems, string type, IEnumerable<Guid> expected, IEnumerable<Guid> actual)
    {
        var e = expected.ToHashSet();
        var a = actual.ToHashSet();
        foreach (var extra in a.Except(e).Order())
        {
            problems.Add($"{type} {extra:D}: extra record (not in the canonical dataset; archived records count)");
        }

        foreach (var missing in e.Except(a).Order())
        {
            problems.Add($"{type} {missing:D}: missing");
        }
    }

    private static void Count(List<string> problems, string what, int expected, int actual)
    {
        if (expected != actual)
        {
            problems.Add($"{what}: {actual} rows, expected {expected}");
        }
    }
}
