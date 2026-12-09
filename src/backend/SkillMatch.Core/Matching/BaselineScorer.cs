using System.Numerics;

namespace SkillMatch.Core.Matching;

/// <summary>Frozen <c>scoring-v1</c> constants (AI_MATCHING_SPEC, D13).</summary>
public static class ScoringV1
{
    public const string Version = "scoring-v1";
    public const decimal RequiredWeight = 0.45m;
    public const decimal PreferredWeight = 0.40m;
    public const decimal ExperienceWeight = 0.15m;

    /// <summary>targetYears when the project has no positive minimumYears.</summary>
    public const decimal DefaultTargetYears = 5m;

    // The weights as integers over 20 (.45 = 9/20, .40 = 8/20, .15 = 3/20), used for the exact comparison key.
    internal const int RequiredTwentieths = 9;
    internal const int PreferredTwentieths = 8;
    internal const int ExperienceTwentieths = 3;
    internal const int WeightDenominator = 20;

    public static decimal TargetYears(decimal? minimumYears) =>
        minimumYears is { } m && m > 0 ? m : DefaultTargetYears;
}

/// <summary>Project inputs to matching: confirmed canonical skill IDs and the gate settings.</summary>
public sealed record MatchProject(
    Guid ProjectId,
    IReadOnlyCollection<Guid> RequiredSkillIds,
    IReadOnlyCollection<Guid> PreferredSkillIds,
    decimal? MinimumYears,
    bool AvailabilityRequired);

/// <summary>
/// Score components, all unrounded. <c>Required</c>, <c>Preferred</c>, <c>Experience</c> ∈ [0,1].
/// Contributions are the weighted terms. They sum to <see cref="BaselineResult.Score"/> exactly for finite decimals and
/// to within the last of 28 decimal digits for repeating fractions (each value is truncated separately).
/// </summary>
public sealed record BaselineComponents(
    decimal Required,
    decimal Preferred,
    decimal Experience,
    decimal TargetYears,
    decimal? TotalYears,
    decimal RequiredContribution,
    decimal PreferredContribution,
    decimal ExperienceContribution);

/// <summary>
/// One ranked eligible candidate. <c>Score</c> is B ∈ [0.45, 1] (unrounded). <c>TieSize</c> counts every
/// eligible candidate in the whole pool (not only the returned top K) with exactly the same score, including this one.
/// <c>ExactScore</c> is B as an exact fraction (key / denominator), reused by hybrid ranking (SM-04).
/// </summary>
public sealed record BaselineResult(
    Guid EmployeeId,
    int Rank,
    decimal Score,
    BaselineComponents Components,
    IReadOnlyList<Guid> MatchedRequiredSkillIds,
    IReadOnlyList<Guid> MatchedPreferredSkillIds,
    IReadOnlyList<Guid> MissingPreferredSkillIds,
    int TieSize,
    ExactRational ExactScore);

/// <summary>
/// Per-gate failure counts among excluded candidates. They can overlap, because one employee can fail several
/// gates; <see cref="BaselineRanking.ExcludedCount"/> is the number of unique excluded employees.
/// </summary>
public sealed record GateFailureCounts(int MissingRequiredSkill, int ExperienceUnknown, int ExperienceBelowMinimum, int AvailabilityNotAvailable);

/// <summary>
/// Result for a whole pool. <c>CandidateCount</c> = non-archived candidates (archived employees are outside the pool).
/// <c>Results</c> holds every eligible candidate in rank order; callers apply top K.
/// </summary>
public sealed record BaselineRanking(
    Guid ProjectId,
    decimal TargetYears,
    int CandidateCount,
    int EligibleCount,
    int ExcludedCount,
    GateFailureCounts ExcludedByGate,
    IReadOnlyList<BaselineResult> Results,
    IReadOnlyList<EligibilityResult> Excluded);

/// <summary>
/// Deterministic structured baseline, <c>scoring-v1</c> (AI_MATCHING_SPEC; frozen, D13/D14):
/// <list type="bullet">
/// <item>Candidates are the same <see cref="EligibilityCandidate"/> inputs, and eligibility comes only from
/// <see cref="EligibilityRules"/> (<c>eligibility-v1</c>); this class adds no gate. Free text is not a scoring input.</item>
/// <item>R = matched required / |required| (1 if none); P = matched preferred / |preferred| (1 if none);
/// E = min(totalYears / target, 1) for known years, 0 for unknown; target = minimumYears when &gt; 0, else 5.</item>
/// <item>B = .45R + .40P + .15E. Skills match by canonical skill ID only.</item>
/// </list>
/// <para><b>Exact comparison (P2 amendment).</b> Within one project every candidate shares the denominators
/// |required|, |preferred| and target. So 20·B·nR·nP·T is an integer:
/// <c>key = 9·r·nP·T + 8·p·nR·T + 3·min(Y,T)·nR·nP</c> (years scaled to integers at the pool's largest decimal
/// scale). Ordering and tie grouping both use this exact key, so mathematically equal scores always tie
/// (then UUID ascending, <see cref="CanonicalUuidOrder"/>) and different scores never collapse, whatever is displayed.
/// The returned decimal values are derived from the same exact fractions. The formula itself is unchanged.</para>
/// No I/O and no external calls.
/// </summary>
public static class BaselineScorer
{
    public static BaselineRanking Rank(MatchProject project, IReadOnlyCollection<EligibilityCandidate> candidates)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(candidates);
        if (candidates.Select(c => c.EmployeeId).Distinct().Count() != candidates.Count)
        {
            throw new ArgumentException("Candidate employee IDs must be unique.", nameof(candidates));
        }

        if (project.MinimumYears is < 0)
        {
            throw new ArgumentOutOfRangeException(nameof(project), "minimumYears must not be negative.");
        }

        var required = project.RequiredSkillIds.Distinct().ToList();
        var preferred = project.PreferredSkillIds.Distinct().Where(id => !required.Contains(id)).ToList();
        var requirements = new EligibilityRequirements(required, project.MinimumYears, project.AvailabilityRequired);

        // Archived employees are outside the candidate pool entirely.
        var pool = candidates.Where(c => !c.Archived).ToList();
        var evaluated = pool.Select(c => (Candidate: c, Eligibility: EligibilityRules.Evaluate(requirements, c))).ToList();
        var eligible = evaluated.Where(x => x.Eligibility.IsEligible).Select(x => x.Candidate).ToList();
        var excluded = evaluated.Where(x => !x.Eligibility.IsEligible).Select(x => x.Eligibility)
            .OrderBy(r => r.EmployeeId, CanonicalUuidOrder.Instance).ToList();

        var target = ScoringV1.TargetYears(project.MinimumYears);
        foreach (var c in eligible)
        {
            if (c.TotalYears is < 0)
            {
                throw new ArgumentOutOfRangeException(nameof(candidates), $"Employee {c.EmployeeId} has negative total years.");
            }
        }

        var yearScale = eligible.Where(c => c.TotalYears is not null).Select(c => (int)c.TotalYears!.Value.Scale)
            .Append(target.Scale).Max();
        var t = ExactDecimal.ToScaledInteger(target, yearScale);
        var nR = Math.Max(required.Count, 1);
        var nP = Math.Max(preferred.Count, 1);
        var denominator = ScoringV1.WeightDenominator * (BigInteger)nR * nP * t;

        var scored = eligible.Select(c =>
        {
            var skills = c.ConfirmedSkillIds as IReadOnlySet<Guid> ?? c.ConfirmedSkillIds.ToHashSet();
            var matchedRequired = required.Where(skills.Contains).ToList();
            var matchedPreferred = preferred.Where(skills.Contains).ToList();
            var missingPreferred = preferred.Where(id => !skills.Contains(id)).ToList();
            var r = required.Count == 0 ? 1 : matchedRequired.Count;
            var p = preferred.Count == 0 ? 1 : matchedPreferred.Count;
            var y = c.TotalYears is { } years ? BigInteger.Min(ExactDecimal.ToScaledInteger(years, yearScale), t) : BigInteger.Zero;

            var requiredTerm = ScoringV1.RequiredTwentieths * (BigInteger)r * nP * t;
            var preferredTerm = ScoringV1.PreferredTwentieths * (BigInteger)p * nR * t;
            var experienceTerm = ScoringV1.ExperienceTwentieths * y * nR * nP;
            var key = requiredTerm + preferredTerm + experienceTerm;

            var components = new BaselineComponents(
                ExactDecimal.FromFraction(r, nR),
                ExactDecimal.FromFraction(p, nP),
                ExactDecimal.FromFraction(y, t),
                target,
                c.TotalYears,
                ExactDecimal.FromFraction(requiredTerm, denominator),
                ExactDecimal.FromFraction(preferredTerm, denominator),
                ExactDecimal.FromFraction(experienceTerm, denominator));
            return (c.EmployeeId, Key: key, Score: ExactDecimal.FromFraction(key, denominator), components, matchedRequired, matchedPreferred, missingPreferred);
        }).ToList();

        var tieSizes = scored.GroupBy(s => s.Key).ToDictionary(g => g.Key, g => g.Count());
        var ordered = scored
            .OrderByDescending(s => s.Key)
            .ThenBy(s => s.EmployeeId, CanonicalUuidOrder.Instance)
            .Select((s, i) => new BaselineResult(
                s.EmployeeId, i + 1, s.Score, s.components, s.matchedRequired, s.matchedPreferred, s.missingPreferred, tieSizes[s.Key],
                ExactRational.Create(s.Key, denominator)))
            .ToList();

        var gates = new GateFailureCounts(
            excluded.Count(e => e.FailedGates.HasFlag(EligibilityGate.MissingRequiredSkill)),
            excluded.Count(e => e.FailedGates.HasFlag(EligibilityGate.ExperienceUnknown)),
            excluded.Count(e => e.FailedGates.HasFlag(EligibilityGate.ExperienceBelowMinimum)),
            excluded.Count(e => e.FailedGates.HasFlag(EligibilityGate.AvailabilityNotAvailable)));

        return new BaselineRanking(project.ProjectId, target, pool.Count, ordered.Count, excluded.Count, gates, ordered, excluded);
    }
}
