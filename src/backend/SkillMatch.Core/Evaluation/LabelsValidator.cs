using SkillMatch.Core.Dataset;
using SkillMatch.Core.Matching;

namespace SkillMatch.Core.Evaluation;

public sealed record ProjectCoverage(
    string ProjectKey,
    Guid ProjectId,
    int EligiblePool,
    int EligibleLabeled,
    int EligibleReviewed,
    int IneligibleSampled,
    int IneligibleReviewed);

public sealed record LabelValidationReport(IReadOnlyList<string> Problems, IReadOnlyList<ProjectCoverage> Coverage)
{
    public bool IsValid => Problems.Count == 0;
}

/// <summary>
/// Checks the versioned evaluation files against the current dataset: split shape, dataset hash, the
/// recomputed pools and ineligible sample, exact label coverage and per-row status rules.
/// </summary>
public static class LabelsValidator
{
    public const int MaxReviewerNotes = 2_000;

    public static IReadOnlyList<string> ValidateSplit(SplitFile split, SyntheticDataset dataset) => ValidateSplit(split, dataset, requireCanonicalSize: true);

    /// <summary><paramref name="requireCanonicalSize"/> = false skips only the 5-dev/10-test size rule (independent SM-06 fixtures, D87).</summary>
    internal static IReadOnlyList<string> ValidateSplit(SplitFile split, SyntheticDataset dataset, bool requireCanonicalSize)
    {
        ArgumentNullException.ThrowIfNull(split);
        ArgumentNullException.ThrowIfNull(dataset);
        var problems = new List<string>();
        if (split.DatasetVersion != dataset.Version)
        {
            problems.Add($"split.json datasetVersion '{split.DatasetVersion}' does not match dataset '{dataset.Version}'.");
        }

        if (requireCanonicalSize && (split.Dev.Count != 5 || split.Test.Count != 10))
        {
            problems.Add($"Split must have 5 dev and 10 test projects (found {split.Dev.Count} dev, {split.Test.Count} test).");
        }

        var all = split.Dev.Concat(split.Test).ToList();
        if (all.Select(e => e.Id).Distinct().Count() != all.Count)
        {
            problems.Add("A project appears more than once in the split.");
        }

        var byId = dataset.Projects.ToDictionary(p => p.Id);
        foreach (var entry in all)
        {
            if (!byId.TryGetValue(entry.Id, out var p) || p.Key != entry.Key)
            {
                problems.Add($"Split entry {entry.Key} ({entry.Id}) does not match a dataset project.");
            }
        }

        var missing = dataset.Projects.Where(p => all.All(e => e.Id != p.Id)).Select(p => p.Key).ToList();
        if (missing.Count > 0)
        {
            problems.Add($"Projects not assigned to a split: {string.Join(", ", missing)}.");
        }

        return problems;
    }

    public static LabelValidationReport Validate(LabelsFile labels, SyntheticDataset dataset, SplitFile split, IneligibleSampleFile sample) =>
        Validate(labels, dataset, split, sample, requireCanonicalSize: true);

    internal static LabelValidationReport Validate(LabelsFile labels, SyntheticDataset dataset, SplitFile split, IneligibleSampleFile sample, bool requireCanonicalSize)
    {
        ArgumentNullException.ThrowIfNull(labels);
        ArgumentNullException.ThrowIfNull(dataset);
        ArgumentNullException.ThrowIfNull(split);
        ArgumentNullException.ThrowIfNull(sample);
        var problems = new List<string>(ValidateSplit(split, dataset, requireCanonicalSize));

        if (labels.LabelFormat != LabelsFile.CurrentFormat)
        {
            problems.Add($"labels.json labelFormat must be '{LabelsFile.CurrentFormat}'.");
        }

        if (labels.DatasetVersion != dataset.Version || labels.DatasetSha256 != dataset.Sha256)
        {
            problems.Add($"labels.json was prepared for dataset {labels.DatasetVersion} ({labels.DatasetSha256}); current dataset is {dataset.Version} ({dataset.Sha256}). Labels are stale.");
        }

        if (labels.EligibilityVersion != EligibilityRules.Version || sample.EligibilityVersion != EligibilityRules.Version)
        {
            problems.Add($"Eligibility version must be '{EligibilityRules.Version}'.");
        }

        if (sample.DatasetSha256 != dataset.Sha256)
        {
            problems.Add("ineligible-sample.json was drawn for a different dataset hash.");
        }

        var pools = LabelPools.Compute(dataset, split);
        var expectedSample = LabelPools.BuildSampleFile(dataset, pools, sample.Seed, sample.SampleSizePerTestProject);
        if (EvaluationJson.Serialize(expectedSample) != EvaluationJson.Serialize(sample))
        {
            problems.Add("ineligible-sample.json does not match the recomputed pools/sample (run `labels pools`).");
        }

        var required = LabelPools.RequiredLabelKeys(pools, sample);
        var requiredSet = required.ToDictionary(k => (k.ProjectId, k.EmployeeId), k => k.Pool);
        var seen = new HashSet<(Guid, Guid)>();
        foreach (var row in labels.Labels)
        {
            var key = (row.ProjectId, row.EmployeeId);
            var name = $"label {row.ProjectId}/{row.EmployeeId}";
            if (!seen.Add(key))
            {
                problems.Add($"Duplicate {name}.");
                continue;
            }

            if (!requiredSet.TryGetValue(key, out var pool))
            {
                problems.Add($"Unexpected {name}: not an eligible test pair or sampled ineligible pair.");
                continue;
            }

            if (row.Pool != pool)
            {
                problems.Add($"{name} has pool '{row.Pool}' but the recomputed pool is '{pool}'.");
            }

            problems.AddRange(ValidateRow(row, dataset.Version).Select(p => $"{name}: {p}"));
        }

        var missing = required.Where(k => !seen.Contains((k.ProjectId, k.EmployeeId))).ToList();
        if (missing.Count > 0)
        {
            problems.Add($"{missing.Count} required label rows are missing (unjudged), e.g. {string.Join(", ", missing.Take(3).Select(m => $"{m.ProjectId}/{m.EmployeeId}"))}.");
        }

        var coverage = pools.Where(p => p.Split == "test").Select(p =>
        {
            var rows = labels.Labels.Where(l => l.ProjectId == p.Project.Id).ToList();
            var eligible = rows.Where(r => r.Pool == LabelPool.Eligible).ToList();
            var ineligible = rows.Where(r => r.Pool == LabelPool.IneligibleSample).ToList();
            return new ProjectCoverage(
                p.Project.Key,
                p.Project.Id,
                p.Eligible.Count,
                eligible.Count,
                eligible.Count(r => r.Status == LabelStatus.Reviewed),
                ineligible.Count,
                ineligible.Count(r => r.Status == LabelStatus.Reviewed));
        }).ToList();

        return new LabelValidationReport(problems, coverage);
    }

    public static IEnumerable<string> ValidateRow(LabelRow row, string datasetVersion)
    {
        ArgumentNullException.ThrowIfNull(row);
        if (row.DatasetVersion != datasetVersion)
        {
            yield return $"datasetVersion '{row.DatasetVersion}' differs from '{datasetVersion}'.";
        }

        if (row.ProposedGrade is not (>= 0 and <= 3))
        {
            yield return "proposedGrade must be 0–3.";
        }

        if (string.IsNullOrWhiteSpace(row.Rationale))
        {
            yield return "rationale is required.";
        }

        if (string.IsNullOrWhiteSpace(row.ProposedBy))
        {
            yield return "proposedBy is required.";
        }

        if (row.ReviewerNotes is { Length: > MaxReviewerNotes })
        {
            yield return $"reviewerNotes exceeds {MaxReviewerNotes} characters.";
        }

        switch (row.Status)
        {
            case LabelStatus.Provisional:
                if (row.Grade is not null || row.ReviewedBy is not null || row.ReviewedAt is not null)
                {
                    yield return "provisional rows must have grade, reviewedBy and reviewedAt null.";
                }

                break;
            case LabelStatus.Reviewed:
                if (row.Grade is not (>= 0 and <= 3) || string.IsNullOrWhiteSpace(row.ReviewedBy) || row.ReviewedAt is null)
                {
                    yield return "reviewed rows need grade 0–3, reviewedBy and reviewedAt.";
                }

                break;
            default:
                yield return $"status must be '{LabelStatus.Provisional}' or '{LabelStatus.Reviewed}'.";
                break;
        }
    }
}
