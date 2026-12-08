using SkillMatch.Core.Evaluation;

namespace SkillMatch.UnitTests.Evaluation;

public sealed class LabelPoolsTests
{
    [Fact]
    public void Pools_follow_eligibility_gates()
    {
        var dataset = EvaluationFixture.Dataset();
        var pools = LabelPools.Compute(dataset, EvaluationFixture.Split());
        var a = pools.Single(p => p.Project.Key == "prj-test-a");
        var b = pools.Single(p => p.Project.Key == "prj-test-b");

        // Java required, no minimum: Alpha and Beta (unknown years allowed).
        Assert.Equal(2, a.Eligible.Count);
        // SQL required, minimum 5: Alpha (6) and Delta (9); availability not required.
        Assert.Equal(2, b.Eligible.Count);
        Assert.All(pools, p => Assert.Equal("test", p.Split));
    }

    [Fact]
    public void Ineligible_sample_is_deterministic_and_bounded()
    {
        var ids = Enumerable.Range(1, 20).Select(i => Guid.Parse($"00000000-0000-0000-0000-{i:D12}")).ToList();
        var project = Guid.Parse("10000000-0000-0000-0000-000000000000");
        var first = LabelPools.SampleIneligible(project, ids, "seed", 5);
        var second = LabelPools.SampleIneligible(project, ids.AsEnumerable().Reverse(), "seed", 5);
        var otherSeed = LabelPools.SampleIneligible(project, ids, "other", 5);

        Assert.Equal(5, first.Count);
        Assert.Equal(first, second);
        Assert.NotEqual(first, otherSeed);
        Assert.Equal(3, LabelPools.SampleIneligible(project, ids.Take(3), "seed", 5).Count);
    }

    [Fact]
    public void Sample_file_lists_gate_counts_and_samples_only_test_projects()
    {
        var dataset = EvaluationFixture.Dataset();
        var split = new SplitFile("synthetic-v1", [EvaluationFixture.Split().Test[0]], [EvaluationFixture.Split().Test[1]]);
        var sample = LabelPools.BuildSampleFile(dataset, LabelPools.Compute(dataset, split), "s", 5);
        var dev = sample.Projects.Single(p => p.Split == "dev");
        var test = sample.Projects.Single(p => p.Split == "test");
        Assert.Empty(dev.SampledIneligibleEmployeeIds);
        Assert.Equal(2, test.SampledIneligibleEmployeeIds.Count);
        // prj-test-b (SQL, min 5): Beta lacks SQL and has unknown years; Gamma lacks SQL and has 2 years.
        Assert.Equal(2, test.ExcludedByGate.MissingRequiredSkill);
        Assert.Equal(1, test.ExcludedByGate.ExperienceUnknown);
        Assert.Equal(1, test.ExcludedByGate.ExperienceBelowMinimum);
    }
}
