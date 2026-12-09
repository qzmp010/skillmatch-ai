using SkillMatch.Core.Dataset;
using SkillMatch.Core.Domain;
using SkillMatch.Core.Evaluation;
using SkillMatch.Core.Skills;

namespace SkillMatch.UnitTests.Dataset;

/// <summary>Checks the committed canonical files in data/synthetic/v1 and data/evaluation/v1.</summary>
public sealed class SyntheticDatasetFilesTests
{
    private static readonly string Root = FindRoot();
    private static readonly SyntheticDataset Data = SyntheticDataset.Load(Path.Combine(Root, "data", "synthetic", "v1"));
    private static readonly SplitFile Split = Read<SplitFile>("split.json");
    private static readonly LabelsFile Labels = Read<LabelsFile>("labels.json");
    private static readonly IneligibleSampleFile Sample = Read<IneligibleSampleFile>("ineligible-sample.json");

    private static string FindRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "SkillMatch.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("Repository root not found.");
    }

    private static T Read<T>(string file) => EvaluationJson.Deserialize<T>(File.ReadAllText(Path.Combine(Root, "data", "evaluation", "v1", file)));

    [Fact]
    public void Dataset_has_exactly_80_employees_and_15_projects_and_passes_validation()
    {
        Assert.Equal(80, Data.Employees.Count);
        Assert.Equal(15, Data.Projects.Count);
        Assert.Equal("synthetic-v1", Data.Version);
        Assert.Empty(DatasetValidator.Validate(Data, 2026));
    }

    [Fact]
    public void Identifiers_are_unique_and_deterministic()
    {
        var all = Data.Skills.Select(s => (s.Key, s.Id)).Concat(Data.Employees.Select(e => (e.Key, e.Id))).Concat(Data.Projects.Select(p => (p.Key, p.Id))).ToList();
        Assert.Equal(all.Count, all.Select(x => x.Id).Distinct().Count());
        Assert.All(all, x => Assert.Equal(DeterministicGuid.Create(SyntheticDataset.IdNamespace, x.Key), x.Id));
    }

    [Fact]
    public void Split_is_5_development_and_10_test_projects_covering_all_projects()
    {
        Assert.Empty(LabelsValidator.ValidateSplit(Split, Data));
        Assert.Equal(5, Split.Dev.Count);
        Assert.Equal(10, Split.Test.Count);
    }

    [Fact]
    public void Catalog_keeps_Java_and_JavaScript_distinct_and_JS_maps_only_to_JavaScript()
    {
        var java = Data.Skills.Single(s => s.Name == "Java");
        var js = Data.Skills.Single(s => s.Name == "JavaScript");
        Assert.NotEqual(java.Id, js.Id);
        Assert.Contains("JS", js.Aliases!);
        Assert.DoesNotContain(java.Aliases ?? [], a => SkillNameNormalizer.Normalize(a) == "js");
    }

    [Fact]
    public void Dataset_varies_experience_and_availability()
    {
        Assert.InRange(Data.Employees.Count(e => e.TotalYears is null), 5, 15);
        Assert.All(Availability.All, a => Assert.Contains(Data.Employees, e => e.Availability == a));
        Assert.Contains(Data.Projects, p => p.AvailabilityRequired);
        Assert.Contains(Data.Projects, p => p.MinimumYears is > 0);
        Assert.Contains(Data.Projects, p => p.MinimumYears is null);
    }

    [Fact]
    public void Pools_have_expected_shape_including_a_zero_eligible_dev_project()
    {
        var pools = LabelPools.Compute(Data, Split);
        Assert.Contains(pools, p => p.Split == "dev" && p.Eligible.Count == 0);
        Assert.All(pools.Where(p => p.Split == "test"), p => Assert.InRange(p.Eligible.Count, 8, 25));
    }

    [Fact]
    public void Labels_cover_every_eligible_test_pair_and_the_sample_and_are_all_owner_reviewed()
    {
        // State after the owner's independent review was imported (commit a76493a, 2026-12-08): all 148 rows reviewed.
        // Asserts structure only; no grade values are inspected or compared here.
        var report = LabelsValidator.Validate(Labels, Data, Split, Sample);
        Assert.True(report.IsValid, string.Join("\n", report.Problems));
        Assert.All(report.Coverage, c => Assert.Equal(c.EligiblePool, c.EligibleLabeled));
        Assert.All(Labels.Labels, l =>
        {
            Assert.Equal(LabelStatus.Reviewed, l.Status);
            Assert.InRange(l.Grade!.Value, 0, 3);
            Assert.False(string.IsNullOrWhiteSpace(l.ReviewedBy));
            Assert.NotNull(l.ReviewedAt);
            Assert.InRange(l.ProposedGrade!.Value, 0, 3); // the AI proposal is retained, never overwritten
            Assert.Contains("not owner-reviewed", l.ProposedBy, StringComparison.Ordinal);
        });
        Assert.Equal(Sample.Projects.Where(p => p.Split == "test").Sum(p => p.SampledIneligibleEmployeeIds.Count), Labels.Labels.Count(l => l.Pool == LabelPool.IneligibleSample));
    }

    [Fact]
    public void Review_export_of_committed_labels_contains_no_proposals()
    {
        var rows = ReviewWorkflow.BuildReviewRows(Data, Split, Labels);
        var rationales = Labels.Labels.Select(l => l.Rationale).ToHashSet(StringComparer.Ordinal);
        Assert.DoesNotContain(rows.Skip(1).SelectMany(r => r), rationales.Contains);
        Assert.Equal(Labels.Labels.Count + 1, rows.Count);
    }
}
