using SkillMatch.Core.Evaluation;

namespace SkillMatch.UnitTests.Evaluation;

/// <summary>
/// Independent fixtures for metrics-v1. Expected values are written as closed-form hand calculations (gain 2^g − 1,
/// discount 1/log2(rank + 1)), not by calling the implementation. Grade lists are synthetic and unrelated to any label.
/// </summary>
public sealed class RankingMetricsTests
{
    private const double Tol = 1e-12;
    private static readonly int[] GradeValues = [0, 1, 2, 3];
    private static readonly double[] ExpectedGains = [0.0, 1.0, 3.0, 7.0];
    private static readonly int[] DescendingKeys = [6, 5, 4, 3, 2, 1];
    private static readonly int[] MixedKeys = [9, 7, 7, 7, 4, 4];

    private static double D(int rank) => 1 / Math.Log2(rank + 1);

    private static List<TieGroup> Groups(params (int Start, int End)[] g) => g.Select(x => new TieGroup(x.Start, x.End)).ToList();

    [Fact]
    public void Gains_and_relevance_threshold()
    {
        Assert.Equal(ExpectedGains, GradeValues.Select(RankingMetrics.Gain));
        Assert.False(RankingMetrics.IsRelevant(1));
        Assert.True(RankingMetrics.IsRelevant(2));
        Assert.True(RankingMetrics.IsRelevant(3));
    }

    [Fact]
    public void No_ties_deterministic_and_expected_agree()
    {
        int[] grades = [3, 0, 2, 1, 0, 2];
        var m = RankingMetrics.Deterministic(grades);
        Assert.Equal(6, m.PoolSize);
        Assert.Equal(5, m.Returned);
        Assert.Equal(2, m.RelevantInTopK);
        Assert.Equal(3, m.RelevantInPool);
        Assert.Equal(0.4, m.PrecisionAtK, Tol);
        Assert.Equal(2.0 / 3, m.RecallAtK!.Value, Tol);
        var dcg = (7 * D(1)) + (3 * D(3)) + (1 * D(4));
        var idcg = (7 * D(1)) + (3 * D(2)) + (3 * D(3)) + (1 * D(4));
        Assert.Equal(dcg, m.DcgAtK, Tol);
        Assert.Equal(idcg, m.IdealDcgAtK, Tol);
        Assert.Equal(dcg / idcg, m.NdcgAtK!.Value, Tol);

        var groups = RankingMetrics.TieGroups(DescendingKeys, (a, b) => a == b);
        Assert.Equal(6, groups.Count);
        var e = RankingMetrics.Expected(grades, groups);
        Assert.Equal(m.PrecisionAtK, e.PrecisionAtK, Tol);
        Assert.Equal(m.RecallAtK!.Value, e.RecallAtK!.Value, Tol);
        Assert.Equal(m.NdcgAtK!.Value, e.NdcgAtK!.Value, Tol);
        Assert.Equal(0, e.TieGroupCount);
        Assert.Empty(e.StraddlingGroups);
    }

    [Fact]
    public void Tie_inside_top_k_changes_dcg_but_not_precision()
    {
        int[] grades = [3, 2, 0, 1, 0]; // ranks 2–3 tied
        var groups = Groups((1, 1), (2, 3), (4, 4), (5, 5));
        var m = RankingMetrics.Deterministic(grades);
        var e = RankingMetrics.Expected(grades, groups);
        Assert.Equal(0.4, m.PrecisionAtK, Tol);
        Assert.Equal(0.4, e.PrecisionAtK, Tol); // the whole group is inside the top 5
        Assert.Equal(1.0, e.RecallAtK!.Value, Tol);
        Assert.Equal((7 * D(1)) + (3 * D(2)) + (1 * D(4)), m.DcgAtK, Tol);
        Assert.Equal((7 * D(1)) + (1.5 * D(2)) + (1.5 * D(3)) + (1 * D(4)), e.DcgAtK, Tol);
        Assert.Equal(1, e.TieGroupCount);
        Assert.Equal(2, e.TiedCandidates);
        Assert.Empty(e.StraddlingGroups);
    }

    [Fact]
    public void Tie_crossing_the_cutoff_with_mixed_grades()
    {
        int[] grades = [3, 2, 2, 0, 0, 3, 0]; // ranks 3–7 tied: grades 2,0,0,3,0
        var groups = Groups((1, 1), (2, 2), (3, 7));
        var m = RankingMetrics.Deterministic(grades);
        Assert.Equal(3, m.RelevantInTopK);
        Assert.Equal(4, m.RelevantInPool);
        Assert.Equal(0.6, m.PrecisionAtK, Tol);
        Assert.Equal(0.75, m.RecallAtK!.Value, Tol);

        var e = RankingMetrics.Expected(grades, groups);
        // Group mean relevance 2/5 = 0.4 and mean gain (3+0+0+7+0)/5 = 2 at ranks 3, 4, 5.
        Assert.Equal(3.2, e.ExpectedRelevantInTopK, Tol);
        Assert.Equal(0.64, e.PrecisionAtK, Tol);
        Assert.Equal(0.8, e.RecallAtK!.Value, Tol);
        var expectedDcg = (7 * D(1)) + (3 * D(2)) + (2 * (D(3) + D(4) + D(5)));
        var idcg = (7 * D(1)) + (7 * D(2)) + (3 * D(3)) + (3 * D(4));
        Assert.Equal(expectedDcg, e.DcgAtK, Tol);
        Assert.Equal(expectedDcg / idcg, e.NdcgAtK!.Value, Tol);
        Assert.Equal(new[] { new TieGroup(3, 7) }, e.StraddlingGroups);
    }

    [Fact]
    public void All_candidates_tied()
    {
        int[] grades = [3, 2, 0, 0, 1, 0, 0, 0];
        var e = RankingMetrics.Expected(grades, Groups((1, 8)));
        // Mean relevance 2/8, mean gain (7+3+0+0+1+0+0+0)/8 = 11/8 at every one of the 5 positions.
        Assert.Equal(1.25, e.ExpectedRelevantInTopK, Tol);
        Assert.Equal(0.25, e.PrecisionAtK, Tol);
        Assert.Equal(0.625, e.RecallAtK!.Value, Tol);
        Assert.Equal(11.0 / 8 * (D(1) + D(2) + D(3) + D(4) + D(5)), e.DcgAtK, Tol);
        Assert.Equal(new[] { new TieGroup(1, 8) }, e.StraddlingGroups);
        Assert.Equal(8, e.TiedCandidates);
    }

    [Fact]
    public void Undefined_values_are_null_not_zero()
    {
        var noneRelevant = RankingMetrics.Deterministic([1, 0, 0]);
        Assert.Null(noneRelevant.RecallAtK);
        Assert.NotNull(noneRelevant.NdcgAtK); // a grade-1 candidate gives IDCG > 0
        Assert.Equal(0.0, noneRelevant.PrecisionAtK);

        var allZero = RankingMetrics.Deterministic([0, 0]);
        Assert.Null(allZero.RecallAtK);
        Assert.Null(allZero.NdcgAtK);
        var allZeroExpected = RankingMetrics.Expected([0, 0], Groups((1, 2)));
        Assert.Null(allZeroExpected.RecallAtK);
        Assert.Null(allZeroExpected.NdcgAtK);

        var empty = RankingMetrics.Deterministic([]);
        Assert.Equal(0, empty.Returned);
        Assert.Equal(0.0, empty.PrecisionAtK);
        Assert.Null(empty.RecallAtK);
        Assert.Null(empty.NdcgAtK);
        Assert.Empty(RankingMetrics.TieGroups(Array.Empty<int>(), (a, b) => a == b));
    }

    [Fact]
    public void Pool_smaller_than_k_keeps_the_fixed_denominator()
    {
        var m = RankingMetrics.Deterministic([3, 2]);
        Assert.Equal(2, m.Returned);
        Assert.Equal(0.4, m.PrecisionAtK, Tol); // 2 relevant / 5
        Assert.Equal(1.0, m.RecallAtK!.Value, Tol);
        Assert.Equal(1.0, m.NdcgAtK!.Value, Tol);
    }

    [Fact]
    public void Tie_groups_follow_comparison_keys_and_must_partition_the_ranking()
    {
        var groups = RankingMetrics.TieGroups(MixedKeys, (a, b) => a == b);
        Assert.Equal(Groups((1, 1), (2, 4), (5, 6)), groups);
        Assert.Throws<ArgumentException>(() => RankingMetrics.Expected([1, 2, 3], Groups((1, 1), (3, 3))));
        Assert.Throws<ArgumentException>(() => RankingMetrics.Deterministic([4]));
    }

    [Fact]
    public void Macro_average_reports_its_denominator()
    {
        var macro = RankingMetrics.Macro([0.5, null, 1.0]);
        Assert.Equal(0.75, macro.Mean!.Value, Tol);
        Assert.Equal(2, macro.Defined);
        Assert.Equal(1, macro.Undefined);
        Assert.Null(RankingMetrics.Macro([null, null]).Mean);
    }

    [Fact]
    public void Differences_count_better_equal_worse_over_jointly_defined_projects()
    {
        var d = RankingMetrics.Difference([(0.4, 0.6), (0.5, 0.5), (null, 1.0), (0.8, 0.6)]);
        Assert.Equal(3, d.Projects);
        Assert.Equal(1, d.Better);
        Assert.Equal(1, d.Equal);
        Assert.Equal(1, d.Worse);
        Assert.Equal(0.0, d.MeanDifference!.Value, 1e-9);
    }

    [Fact]
    public void Latency_statistics_use_the_documented_methods()
    {
        var twenty = Enumerable.Range(1, 20).Select(i => (double)i).ToList();
        Assert.Equal(10.5, LatencyStatistics.Median(twenty));
        Assert.Equal(19.0, LatencyStatistics.P95(twenty)); // ceil(0.95·20) = 19th smallest
        Assert.Equal(3.0, LatencyStatistics.Median([5, 1, 4, 2, 3]));
        Assert.Equal(5.0, LatencyStatistics.P95([5, 1, 4, 2, 3])); // ceil(4.75) = 5th
        Assert.Throws<ArgumentException>(() => LatencyStatistics.Median([]));
    }
}
