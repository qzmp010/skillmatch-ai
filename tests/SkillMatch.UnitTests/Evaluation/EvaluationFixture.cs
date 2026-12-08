using System.Text.Json;
using SkillMatch.Core.Dataset;
using SkillMatch.Core.Evaluation;
using SkillMatch.Core.Matching;

namespace SkillMatch.UnitTests.Evaluation;

/// <summary>TEST-ONLY tiny synthetic dataset (separate from data/synthetic/v1) for review/label workflow tests.</summary>
internal static class EvaluationFixture
{
    private static Guid Id(string key) => DeterministicGuid.Create(SyntheticDataset.IdNamespace, key);

    public static SyntheticDataset Dataset(string experienceSuffix = "")
    {
        var skills = new
        {
            datasetVersion = "synthetic-v1",
            skills = new[]
            {
                new { key = "skill-java", id = Id("skill-java"), name = "Java", category = "Language", aliases = new[] { "Java SE" } },
                new { key = "skill-js", id = Id("skill-js"), name = "JavaScript", category = "Language", aliases = new[] { "JS" } },
                new { key = "skill-sql", id = Id("skill-sql"), name = "SQL", category = "Language", aliases = Array.Empty<string>() },
            },
        };
        object Emp(string key, string name, decimal? years, string availability, string[] skillKeys, string experience) => new
        {
            key,
            id = Id(key),
            displayName = name,
            title = "Engineer",
            department = (string?)null,
            summary = "=Formula-looking summary, with comma",
            experienceText = experience + experienceSuffix,
            totalYears = years,
            availability,
            skills = skillKeys.Select(k => new { skill = k, proficiency = (int?)3, years = (decimal?)2 }).ToArray(),
            certifications = Array.Empty<object>(),
        };
        var employees = new
        {
            datasetVersion = "synthetic-v1",
            employees = new[]
            {
                Emp("emp-a", "Alpha Test", 6, "Available", ["skill-java", "skill-sql"], "Built \"ledger\" services.\nLine two."),
                Emp("emp-b", "Beta Test", null, "Partial", ["skill-java"], "Java work."),
                Emp("emp-c", "Gamma Test", 2, "Available", ["skill-js"], "Frontend work."),
                Emp("emp-d", "Delta Test", 9, "Unavailable", ["skill-sql"], "-SQL reports."),
            },
        };
        object Proj(string key, string[] required, decimal? min) => new
        {
            key,
            id = Id(key),
            name = key,
            description = "Description for " + key,
            minimumYears = min,
            availabilityRequired = false,
            status = "Active",
            startDate = (string?)null,
            endDate = (string?)null,
            required,
            preferred = Array.Empty<string>(),
        };
        var projects = new { datasetVersion = "synthetic-v1", projects = new[] { Proj("prj-test-a", ["skill-java"], null), Proj("prj-test-b", ["skill-sql"], 5) } };
        return SyntheticDataset.Parse(Bytes(skills), Bytes(employees), Bytes(projects));
    }

    public static SplitFile Split() => new("synthetic-v1", [], [new("prj-test-a", Id("prj-test-a")), new("prj-test-b", Id("prj-test-b"))]);

    public static (LabelsFile Labels, IneligibleSampleFile Sample) Labels(SyntheticDataset dataset, SplitFile split)
    {
        var pools = LabelPools.Compute(dataset, split);
        var sample = LabelPools.BuildSampleFile(dataset, pools, "test-seed", 1);
        var rows = LabelPools.RequiredLabelKeys(pools, sample)
            .Select(k => new LabelRow("synthetic-v1", k.ProjectId, k.EmployeeId, k.Pool, null, 2, "AI rationale text", LabelStatus.Provisional, "test", null, null, null))
            .ToList();
        return (new LabelsFile(LabelsFile.CurrentFormat, dataset.Version, dataset.Sha256, EligibilityRules.Version, rows), sample);
    }

    private static readonly JsonSerializerOptions WebOptions = new(JsonSerializerDefaults.Web);

    private static byte[] Bytes(object value) => JsonSerializer.SerializeToUtf8Bytes(value, WebOptions);
}
