using SkillMatch.Core.Dataset;
using SkillMatch.Core.Domain;
using SkillMatch.Core.Validation;

namespace SkillMatch.UnitTests.Dataset;

public sealed class DatasetPrimitivesTests
{
    [Fact]
    public void Deterministic_guid_is_stable_versioned_and_name_sensitive()
    {
        var a = DeterministicGuid.Create("ns", "emp-001");
        Assert.Equal(a, DeterministicGuid.Create("ns", "emp-001"));
        Assert.NotEqual(a, DeterministicGuid.Create("ns", "emp-002"));
        Assert.NotEqual(a, DeterministicGuid.Create("other", "emp-001"));
        Assert.Equal('8', a.ToString()[14]);
        // Cross-checked value (also produced by the dataset authoring script).
        Assert.Equal(Guid.Parse("dd123216-d7fe-8893-b09c-fdae07acec19"), DeterministicGuid.Create(SyntheticDataset.IdNamespace, "prj-test-01"));
    }

    [Fact]
    public void Dataset_hash_depends_on_exact_bytes_and_order()
    {
        byte[] a = [1, 2], b = [3], c = [4];
        Assert.Equal(SyntheticDataset.ComputeSha256([a, b, c]), SyntheticDataset.ComputeSha256([a, b, c]));
        Assert.NotEqual(SyntheticDataset.ComputeSha256([a, b, c]), SyntheticDataset.ComputeSha256([b, a, c]));
        Assert.NotEqual(SyntheticDataset.ComputeSha256([a, b, c]), SyntheticDataset.ComputeSha256([a, b, [4, 0]]));
    }

    private static EmployeeInput Employee(decimal? years, IReadOnlyList<EmployeeSkillInput> skills, string department = "Dept") =>
        new("Name", "Title", department, "Summary", "Experience", years, Availability.Available, skills, []);

    [Fact]
    public void Employee_fingerprint_ignores_skill_order_decimal_scale_and_blank_vs_null()
    {
        var s1 = new EmployeeSkillInput(Guid.Parse("00000000-0000-0000-0000-000000000001"), 3, 2m);
        var s2 = new EmployeeSkillInput(Guid.Parse("00000000-0000-0000-0000-000000000002"));
        var a = RecordFingerprint.Employee(Employee(5m, [s1, s2]), false);
        var b = RecordFingerprint.Employee(Employee(5.0m, [s2, s1 with { Years = 2.0m, Source = SkillSource.Manual }]), false);
        Assert.Equal(a, b);
        Assert.Equal(
            RecordFingerprint.Employee(Employee(5m, [], department: "  "), false),
            RecordFingerprint.Employee(new EmployeeInput("Name", "Title", null, "Summary", "Experience", 5m, Availability.Available, [], []), false));
    }

    [Fact]
    public void Employee_fingerprint_detects_relevant_changes_and_archive()
    {
        var s1 = new EmployeeSkillInput(Guid.Parse("00000000-0000-0000-0000-000000000001"), 3);
        var baseline = RecordFingerprint.Employee(Employee(5m, [s1]), false);
        Assert.NotEqual(baseline, RecordFingerprint.Employee(Employee(6m, [s1]), false));
        Assert.NotEqual(baseline, RecordFingerprint.Employee(Employee(5m, [s1 with { Proficiency = 4 }]), false));
        Assert.NotEqual(baseline, RecordFingerprint.Employee(Employee(5m, []), false));
        Assert.NotEqual(baseline, RecordFingerprint.Employee(Employee(5m, [s1]), true));
    }

    [Fact]
    public void Project_fingerprint_detects_kind_change()
    {
        var id = Guid.Parse("00000000-0000-0000-0000-000000000001");
        ProjectInput P(string kind) => new("P", "D", null, false, ProjectStatus.Active, null, null, [new ProjectSkillInput(id, kind)]);
        Assert.NotEqual(RecordFingerprint.Project(P(SkillKind.Required), false), RecordFingerprint.Project(P(SkillKind.Preferred), false));
    }
}
