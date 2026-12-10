namespace SkillMatch.Core.Evaluation;

/// <summary>One tie group: consecutive ranks (1-based, inclusive) whose ranking comparison keys are exactly equal.</summary>
public sealed record TieGroup(int StartRank, int EndRank)
{
    public int Size => EndRank - StartRank + 1;

    /// <summary>True when the group starts inside the top K and ends below it (it straddles the cutoff).</summary>
    public bool Straddles(int k) => StartRank <= k && EndRank > k;
}

/// <summary>
/// Deterministic metrics of one ranked eligible pool (<c>metrics-v1</c>, EVALUATION_PLAN; D86). Undefined values are
/// <c>null</c>, never zero.
/// </summary>
public sealed record MetricValues(
    int PoolSize,
    int Returned,
    int RelevantInTopK,
    int RelevantInPool,
    double PrecisionAtK,
    double? RecallAtK,
    double DcgAtK,
    double IdealDcgAtK,
    double? NdcgAtK);

/// <summary>
/// Expected metrics over uniformly random orderings within each tie group (D14). <c>null</c> where the deterministic
/// metric is undefined. <see cref="StraddlingGroups"/> lists groups crossing the top-K cutoff.
/// </summary>
public sealed record ExpectedMetricValues(
    double ExpectedRelevantInTopK,
    double PrecisionAtK,
    double? RecallAtK,
    double DcgAtK,
    double? NdcgAtK,
    int TieGroupCount,
    int TiedCandidates,
    IReadOnlyList<TieGroup> StraddlingGroups);

/// <summary>A macro average with its explicit denominator. <see cref="Mean"/> is null when no project defines the metric.</summary>
public sealed record MacroValue(double? Mean, int Defined, int Undefined);

/// <summary>Per-metric hybrid − baseline comparison over projects where both values are defined.</summary>
public sealed record DifferenceSummary(double? MeanDifference, int Projects, int Better, int Equal, int Worse);

/// <summary>
/// Ranking metrics, <c>metrics-v1</c> (frozen before any held-out run; D86):
/// <list type="bullet">
/// <item>Grades 0–3. Binary relevant: grade ≥ 2. Graded gain: 2^grade − 1. Ranks are 1-based; discount 1/log2(rank + 1).</item>
/// <item>P@K = relevant in the top min(K, N) ÷ K (fixed denominator K; missing slots count as non-relevant).</item>
/// <item>R@K = relevant in the top K ÷ relevant in the eligible pool; undefined (null) when the pool has none.</item>
/// <item>NDCG@K = DCG@K ÷ IDCG@K, where IDCG uses the K best grades of the eligible pool; undefined when IDCG = 0.</item>
/// <item>Expected (tie-aware) metrics: each position occupied by a tie group receives the group's mean gain and mean
/// relevance (linearity of expectation over uniformly random orderings within the group). IDCG is constant.</item>
/// </list>
/// Pure functions; no I/O. Grades are passed in ranked order and cover the whole eligible pool (top K is a prefix).
/// </summary>
public static class RankingMetrics
{
    public const string Version = "metrics-v1";
    public const int K = 5;
    public const int RelevantGrade = 2;

    public static bool IsRelevant(int grade) => grade >= RelevantGrade;

    public static double Gain(int grade) => (1 << grade) - 1;

    public static double Discount(int rank) => 1.0 / Math.Log2(rank + 1);

    /// <summary>Groups consecutive ranked items with equal comparison keys. Items must already be in rank order.</summary>
    public static IReadOnlyList<TieGroup> TieGroups<T>(IReadOnlyList<T> ranked, Func<T, T, bool> sameKey)
    {
        ArgumentNullException.ThrowIfNull(ranked);
        ArgumentNullException.ThrowIfNull(sameKey);
        var groups = new List<TieGroup>();
        var start = 0;
        for (var i = 1; i <= ranked.Count; i++)
        {
            if (i == ranked.Count || !sameKey(ranked[i - 1], ranked[i]))
            {
                if (ranked.Count > 0)
                {
                    groups.Add(new TieGroup(start + 1, i));
                }

                start = i;
            }
        }

        return groups;
    }

    public static MetricValues Deterministic(IReadOnlyList<int> gradesInRankOrder, int k = K)
    {
        Validate(gradesInRankOrder, k);
        var n = gradesInRankOrder.Count;
        var returned = Math.Min(k, n);
        var relevantInPool = gradesInRankOrder.Count(IsRelevant);
        var relevantInTop = 0;
        var dcg = 0.0;
        for (var i = 0; i < returned; i++)
        {
            var g = gradesInRankOrder[i];
            relevantInTop += IsRelevant(g) ? 1 : 0;
            dcg += Gain(g) * Discount(i + 1);
        }

        var ideal = IdealDcg(gradesInRankOrder, k);
        return new MetricValues(
            n,
            returned,
            relevantInTop,
            relevantInPool,
            (double)relevantInTop / k,
            relevantInPool == 0 ? null : (double)relevantInTop / relevantInPool,
            dcg,
            ideal,
            ideal == 0 ? null : dcg / ideal);
    }

    public static ExpectedMetricValues Expected(IReadOnlyList<int> gradesInRankOrder, IReadOnlyList<TieGroup> groups, int k = K)
    {
        Validate(gradesInRankOrder, k);
        ArgumentNullException.ThrowIfNull(groups);
        var n = gradesInRankOrder.Count;
        if (groups.Count == 0 ? n != 0 : groups[0].StartRank != 1 || groups[^1].EndRank != n || groups.Zip(groups.Skip(1)).Any(p => p.Second.StartRank != p.First.EndRank + 1))
        {
            throw new ArgumentException("Tie groups must partition ranks 1..N contiguously.", nameof(groups));
        }

        var relevantInPool = gradesInRankOrder.Count(IsRelevant);
        var expectedRelevant = 0.0;
        var dcg = 0.0;
        foreach (var group in groups)
        {
            var members = Enumerable.Range(group.StartRank - 1, group.Size).Select(i => gradesInRankOrder[i]).ToList();
            var meanRelevance = (double)members.Count(IsRelevant) / members.Count;
            var meanGain = members.Sum(Gain) / members.Count;
            for (var rank = group.StartRank; rank <= Math.Min(group.EndRank, k); rank++)
            {
                expectedRelevant += meanRelevance;
                dcg += meanGain * Discount(rank);
            }
        }

        var ideal = IdealDcg(gradesInRankOrder, k);
        var tied = groups.Where(g => g.Size > 1).ToList();
        return new ExpectedMetricValues(
            expectedRelevant,
            expectedRelevant / k,
            relevantInPool == 0 ? null : expectedRelevant / relevantInPool,
            dcg,
            ideal == 0 ? null : dcg / ideal,
            tied.Count,
            tied.Sum(g => g.Size),
            groups.Where(g => g.Straddles(k)).ToList());
    }

    public static double IdealDcg(IReadOnlyList<int> poolGrades, int k = K)
    {
        ArgumentNullException.ThrowIfNull(poolGrades);
        return poolGrades.OrderByDescending(g => g).Take(k).Select((g, i) => Gain(g) * Discount(i + 1)).Sum();
    }

    /// <summary>Mean over defined values; the denominator is reported explicitly and undefined values are never zero.</summary>
    public static MacroValue Macro(IEnumerable<double?> values)
    {
        ArgumentNullException.ThrowIfNull(values);
        var list = values.ToList();
        var defined = list.Where(v => v.HasValue).Select(v => v!.Value).ToList();
        return new MacroValue(defined.Count == 0 ? null : defined.Average(), defined.Count, list.Count - defined.Count);
    }

    /// <summary>Hybrid − baseline over projects where both are defined. Equal means an exact double equality.</summary>
    public static DifferenceSummary Difference(IEnumerable<(double? Baseline, double? Hybrid)> pairs)
    {
        ArgumentNullException.ThrowIfNull(pairs);
        var both = pairs.Where(p => p.Baseline.HasValue && p.Hybrid.HasValue).Select(p => p.Hybrid!.Value - p.Baseline!.Value).ToList();
        return new DifferenceSummary(
            both.Count == 0 ? null : both.Average(),
            both.Count,
            both.Count(d => d > 0),
            both.Count(d => d == 0),
            both.Count(d => d < 0));
    }

    private static void Validate(IReadOnlyList<int> grades, int k)
    {
        ArgumentNullException.ThrowIfNull(grades);
        ArgumentOutOfRangeException.ThrowIfLessThan(k, 1);
        if (grades.Any(g => g is < 0 or > 3))
        {
            throw new ArgumentException("Grades must be 0–3.", nameof(grades));
        }
    }
}

/// <summary>
/// Latency summary method (defined before any held-out run; D86): median = middle value of the sorted samples, or the
/// mean of the two middle values for an even count; P95 = nearest-rank, the ⌈0.95·n⌉-th smallest sample.
/// </summary>
public static class LatencyStatistics
{
    public const string Method = "median: middle of sorted samples (mean of the two middle values for even n); p95: nearest-rank, the ceil(0.95*n)-th smallest sample";

    public static double Median(IReadOnlyCollection<double> samples)
    {
        var s = Sorted(samples);
        var n = s.Count;
        return n % 2 == 1 ? s[n / 2] : (s[(n / 2) - 1] + s[n / 2]) / 2;
    }

    public static double P95(IReadOnlyCollection<double> samples)
    {
        var s = Sorted(samples);
        var rank = (int)Math.Ceiling(0.95 * s.Count);
        return s[Math.Max(rank, 1) - 1];
    }

    private static List<double> Sorted(IReadOnlyCollection<double> samples)
    {
        ArgumentNullException.ThrowIfNull(samples);
        if (samples.Count == 0)
        {
            throw new ArgumentException("At least one sample is required.", nameof(samples));
        }

        return samples.Order().ToList();
    }
}
