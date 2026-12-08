using System.Security.Cryptography;
using System.Text;
using SkillMatch.Core.Dataset;
using SkillMatch.Core.Matching;

namespace SkillMatch.Core.Evaluation;

/// <summary>Eligible and ineligible employees of one project under <see cref="EligibilityRules"/>. No scores, no ranking.</summary>
public sealed record ProjectPool(DatasetProject Project, string Split, IReadOnlyList<EligibilityResult> Eligible, IReadOnlyList<EligibilityResult> Ineligible);

/// <summary>
/// Computes candidate pools from the canonical dataset files (identical to what the seed writes) and draws
/// the fixed-seed ineligible sample (EVALUATION_PLAN). Sampling orders ineligible employees by
/// SHA-256("seed|projectId|employeeId") and takes the first N, so it is reproducible without System.Random.
/// </summary>
public static class LabelPools
{
    public const string DefaultSeed = "sm02-v1";
    public const int DefaultSampleSize = 5;
    public const string SampleMethod = "Order ineligible employees by lowercase hex SHA-256 of UTF-8 \"{seed}|{projectId}|{employeeId}\" ascending; take the first N per test project.";

    public static IReadOnlyList<ProjectPool> Compute(SyntheticDataset dataset, SplitFile split)
    {
        ArgumentNullException.ThrowIfNull(dataset);
        ArgumentNullException.ThrowIfNull(split);
        var splitById = split.Dev.Select(d => (d.Id, Split: "dev")).Concat(split.Test.Select(t => (t.Id, Split: "test")))
            .ToDictionary(x => x.Id, x => x.Split);
        var candidates = dataset.Employees
            .Select(e => new EligibilityCandidate(e.Id, e.Skills.Select(s => dataset.SkillId(s.Skill)).ToHashSet(), e.TotalYears, e.Availability, Archived: false))
            .OrderBy(c => c.EmployeeId)
            .ToList();

        var pools = new List<ProjectPool>();
        foreach (var project in dataset.Projects)
        {
            var requirements = new EligibilityRequirements(
                project.Required.Select(dataset.SkillId).ToList(), project.MinimumYears, project.AvailabilityRequired);
            var results = candidates.Select(c => EligibilityRules.Evaluate(requirements, c)).ToList();
            pools.Add(new ProjectPool(
                project,
                splitById.TryGetValue(project.Id, out var s) ? s : "unassigned",
                results.Where(r => r.IsEligible).ToList(),
                results.Where(r => !r.IsEligible).ToList()));
        }

        return pools;
    }

    public static IReadOnlyList<Guid> SampleIneligible(Guid projectId, IEnumerable<Guid> ineligibleEmployeeIds, string seed, int size)
    {
        ArgumentNullException.ThrowIfNull(ineligibleEmployeeIds);
        ArgumentException.ThrowIfNullOrEmpty(seed);
        ArgumentOutOfRangeException.ThrowIfNegative(size);
        return ineligibleEmployeeIds
            .Distinct()
            .Select(id => (id, key: SampleKey(seed, projectId, id)))
            .OrderBy(x => x.key, StringComparer.Ordinal)
            .Take(size)
            .Select(x => x.id)
            .ToList();
    }

    public static IneligibleSampleFile BuildSampleFile(SyntheticDataset dataset, IReadOnlyList<ProjectPool> pools, string seed, int size)
    {
        ArgumentNullException.ThrowIfNull(dataset);
        ArgumentNullException.ThrowIfNull(pools);
        var projects = pools.Select(p => new ProjectPoolSummary(
            p.Project.Key,
            p.Project.Id,
            p.Split,
            p.Eligible.Count,
            p.Ineligible.Count,
            new GateCounts(
                Count(p, EligibilityGate.MissingRequiredSkill),
                Count(p, EligibilityGate.ExperienceUnknown),
                Count(p, EligibilityGate.ExperienceBelowMinimum),
                Count(p, EligibilityGate.AvailabilityNotAvailable),
                Count(p, EligibilityGate.Archived)),
            p.Split == "test" ? SampleIneligible(p.Project.Id, p.Ineligible.Select(r => r.EmployeeId), seed, size) : []))
            .ToList();
        return new IneligibleSampleFile(dataset.Version, dataset.Sha256, EligibilityRules.Version, seed, size, SampleMethod, projects);
    }

    /// <summary>The exact (projectId, employeeId, pool) set that labels.json must cover.</summary>
    public static IReadOnlyList<(Guid ProjectId, Guid EmployeeId, string Pool)> RequiredLabelKeys(IReadOnlyList<ProjectPool> pools, IneligibleSampleFile sample)
    {
        ArgumentNullException.ThrowIfNull(pools);
        ArgumentNullException.ThrowIfNull(sample);
        var keys = new List<(Guid, Guid, string)>();
        foreach (var pool in pools.Where(p => p.Split == "test"))
        {
            keys.AddRange(pool.Eligible.Select(r => (pool.Project.Id, r.EmployeeId, LabelPool.Eligible)));
            var sampled = sample.Projects.FirstOrDefault(s => s.ProjectId == pool.Project.Id)?.SampledIneligibleEmployeeIds ?? [];
            keys.AddRange(sampled.Select(id => (pool.Project.Id, id, LabelPool.IneligibleSample)));
        }

        return keys;
    }

    private static int Count(ProjectPool pool, EligibilityGate gate) => pool.Ineligible.Count(r => r.FailedGates.HasFlag(gate));

    private static string SampleKey(string seed, Guid projectId, Guid employeeId) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{seed}|{projectId}|{employeeId}")));
}
