using SkillMatch.Core.Domain;

namespace SkillMatch.Core.Matching;

/// <summary>Hard eligibility gates that an employee failed. Several can fail at once.</summary>
[Flags]
public enum EligibilityGate
{
    None = 0,
    MissingRequiredSkill = 1,
    ExperienceUnknown = 2,
    ExperienceBelowMinimum = 4,
    AvailabilityNotAvailable = 8,
    Archived = 16,
}

/// <summary>Confirmed structured inputs of one candidate.</summary>
public sealed record EligibilityCandidate(
    Guid EmployeeId,
    IReadOnlyCollection<Guid> ConfirmedSkillIds,
    decimal? TotalYears,
    string Availability,
    bool Archived);

/// <summary>Project requirements relevant to the gates.</summary>
public sealed record EligibilityRequirements(
    IReadOnlyCollection<Guid> RequiredSkillIds,
    decimal? MinimumYears,
    bool AvailabilityRequired);

public sealed record EligibilityResult(Guid EmployeeId, EligibilityGate FailedGates, IReadOnlyList<Guid> MissingRequiredSkillIds)
{
    public bool IsEligible => FailedGates == EligibilityGate.None;
}

/// <summary>
/// <c>eligibility-v1</c> (AI_MATCHING_SPEC "Eligibility"). Pure and deterministic; computes no score and
/// no order. Shared by the SM-02 label-pool computation and the SM-03+ rankers.
/// <list type="bullet">
/// <item>Every required skill ID must be among the employee's confirmed skills. No inferred, embedding or
/// Claude substitutes. A project without required skills passes this gate only.</item>
/// <item>Experience gate applies only when <c>MinimumYears &gt; 0</c>: total years must be known and at
/// least the minimum. <c>null</c> or <c>0</c> means no minimum, so unknown years pass (clarified 2026-12-08,
/// consistent with targetYears using minimumYears only when &gt; 0; scoring unchanged).</item>
/// <item>When <c>AvailabilityRequired</c> is true, only <c>Available</c> passes (Partial/Unknown/Unavailable fail).</item>
/// <item>Archived employees are never eligible.</item>
/// </list>
/// </summary>
public static class EligibilityRules
{
    public const string Version = "eligibility-v1";

    public static EligibilityResult Evaluate(EligibilityRequirements requirements, EligibilityCandidate candidate)
    {
        ArgumentNullException.ThrowIfNull(requirements);
        ArgumentNullException.ThrowIfNull(candidate);

        var failed = EligibilityGate.None;
        var confirmed = candidate.ConfirmedSkillIds as IReadOnlySet<Guid> ?? candidate.ConfirmedSkillIds.ToHashSet();
        var missing = requirements.RequiredSkillIds.Distinct().Where(id => !confirmed.Contains(id)).Order().ToList();
        if (missing.Count > 0)
        {
            failed |= EligibilityGate.MissingRequiredSkill;
        }

        if (requirements.MinimumYears is { } minimum && minimum > 0)
        {
            if (candidate.TotalYears is null)
            {
                failed |= EligibilityGate.ExperienceUnknown;
            }
            else if (candidate.TotalYears.Value < minimum)
            {
                failed |= EligibilityGate.ExperienceBelowMinimum;
            }
        }

        if (requirements.AvailabilityRequired && !string.Equals(candidate.Availability, Availability.Available, StringComparison.Ordinal))
        {
            failed |= EligibilityGate.AvailabilityNotAvailable;
        }

        if (candidate.Archived)
        {
            failed |= EligibilityGate.Archived;
        }

        return new EligibilityResult(candidate.EmployeeId, failed, missing);
    }
}
