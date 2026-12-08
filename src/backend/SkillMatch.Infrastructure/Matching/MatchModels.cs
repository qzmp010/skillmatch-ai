namespace SkillMatch.Infrastructure.Matching;

public static class MatchStrategy
{
    public const string Baseline = "baseline";
    public const string Semantic = "semantic";
    public const string Hybrid = "hybrid";
    public const string Compare = "compare";

    public static readonly IReadOnlyList<string> All = [Baseline, Semantic, Hybrid, Compare];
    public static readonly IReadOnlyList<string> Implemented = [Baseline];
}

public static class MatchStatus
{
    public const string Ok = "ok";
    public const string NoEligibleCandidates = "noEligibleCandidates";
}

/// <summary>Machine-readable ProblemDetails <c>code</c> values for matching errors.</summary>
public static class MatchErrorCodes
{
    public const string StrategyNotImplemented = "strategyNotImplemented";
    public const string HeldOutProjectLocked = "heldOutProjectLocked";
    public const string HeldOutGuardUnavailable = "heldOutGuardUnavailable";
    public const string ProjectArchived = "projectArchived";
}

/// <summary><c>POST /api/matches</c> body. <c>topK</c> defaults to 5 (1–20). <c>structuredWeight</c> applies to hybrid only.</summary>
public sealed record MatchRequest(Guid? ProjectId, string? Strategy, int? TopK, decimal? StructuredWeight);

public sealed record SkillRefDto(Guid SkillId, string Name);

/// <summary>A stored, confirmed skill fact used as evidence. <c>excerpt</c> is the stored evidence text, if any.</summary>
public sealed record MatchEvidenceDto(Guid SkillId, string Name, string Kind, string Source, string? Excerpt);

public sealed record ScoreContributionsDto(decimal Required, decimal Preferred, decimal Experience);

/// <summary>Unrounded components; <c>contributions</c> are on the 0–100 scale and sum to <c>score</c> (to the last decimal digit for repeating fractions).</summary>
public sealed record ScoreComponentsDto(
    decimal Required,
    decimal Preferred,
    decimal Experience,
    decimal TargetYears,
    decimal? TotalYears,
    ScoreContributionsDto Contributions);

public sealed record MatchResultDto(
    Guid EmployeeId,
    string DisplayName,
    int Rank,
    decimal Score,
    decimal StructuredScore,
    decimal? SemanticScore,
    IReadOnlyList<SkillRefDto> MatchedRequired,
    IReadOnlyList<SkillRefDto> MatchedPreferred,
    IReadOnlyList<SkillRefDto> MissingPreferred,
    decimal ExperienceFactor,
    ScoreComponentsDto Components,
    int TieSize,
    string Availability,
    string Explanation,
    IReadOnlyList<string> Limitations,
    IReadOnlyList<MatchEvidenceDto> Evidence);

public sealed record ScoringWeightsDto(decimal Required, decimal Preferred, decimal Experience);

public sealed record MatchConfigDto(
    string ScoringVersion,
    string EligibilityVersion,
    ScoringWeightsDto Weights,
    decimal TargetYears,
    decimal? StructuredWeight,
    int K,
    string? Model,
    string? ModelDigest,
    string? TemplateVersion);

/// <summary>
/// Per-gate failure counts. They can overlap (one employee can fail several gates); <c>excludedCount</c> on the
/// response is the number of unique excluded employees.
/// </summary>
public sealed record GateCountsDto(int MissingRequiredSkill, int ExperienceUnknown, int ExperienceBelowMinimum, int AvailabilityNotAvailable);

public sealed record MatchTimingDto(decimal TotalMs, decimal ScoringMs);

public sealed record MatchResponse(
    string RequestedStrategy,
    string EffectiveStrategy,
    string Status,
    IReadOnlyList<string> Warnings,
    Guid ProjectId,
    string ProjectName,
    int CandidateCount,
    int EligibleCount,
    int ExcludedCount,
    GateCountsDto ExcludedByGate,
    MatchConfigDto Config,
    MatchTimingDto Timing,
    IReadOnlyList<MatchResultDto> Results);

public sealed record StrategyOptionDto(string Name, bool Available, string? Note);

public sealed record HeldOutGuardDto(bool Enabled, string Status, string? Error, IReadOnlyList<Guid> LockedProjectIds);

public sealed record MatchOptionsDto(
    string ScoringVersion,
    string EligibilityVersion,
    int DefaultTopK,
    int MaxTopK,
    IReadOnlyList<StrategyOptionDto> Strategies,
    HeldOutGuardDto HeldOutGuard);
