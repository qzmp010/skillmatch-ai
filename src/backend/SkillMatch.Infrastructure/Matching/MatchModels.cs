namespace SkillMatch.Infrastructure.Matching;

public static class MatchStrategy
{
    public const string Baseline = "baseline";
    public const string Semantic = "semantic";
    public const string Hybrid = "hybrid";
    public const string Compare = "compare";

    public static readonly IReadOnlyList<string> All = [Baseline, Semantic, Hybrid, Compare];
    public static readonly IReadOnlyList<string> Implemented = [Baseline, Semantic, Hybrid, Compare];
}

public static class MatchStatus
{
    public const string Ok = "ok";
    public const string NoEligibleCandidates = "noEligibleCandidates";

    /// <summary>Single hybrid request: the results are the structured baseline, not hybrid (AI_MATCHING_SPEC "Fallback").</summary>
    public const string Fallback = "fallback";

    /// <summary>Compare request: the baseline column is valid, the semantic and hybrid columns are unavailable.</summary>
    public const string SemanticUnavailable = "semanticUnavailable";

    /// <summary>Compare column status when that strategy could not run.</summary>
    public const string Unavailable = "unavailable";
}

/// <summary>Machine-readable ProblemDetails <c>code</c> values for matching errors.</summary>
public static class MatchErrorCodes
{
    public const string StrategyNotImplemented = "strategyNotImplemented";
    public const string HeldOutProjectLocked = "heldOutProjectLocked";
    public const string HeldOutGuardUnavailable = "heldOutGuardUnavailable";
    public const string ProjectArchived = "projectArchived";
    public const string SemanticUnavailable = "semanticUnavailable";
}

/// <summary><c>POST /api/matches</c> body. <c>topK</c> defaults to 5 (1–20). <c>structuredWeight</c> overrides are rejected (D17, 14e).</summary>
public sealed record MatchRequest(Guid? ProjectId, string? Strategy, int? TopK, decimal? StructuredWeight);

public sealed record SkillRefDto(Guid SkillId, string Name);

/// <summary>A stored, confirmed skill fact used as evidence. <c>excerpt</c> is the stored evidence text, if any.</summary>
public sealed record MatchEvidenceDto(Guid SkillId, string Name, string Kind, string Source, string? Excerpt);

/// <summary>Baseline (structured) points of B on the 0–100 scale: 45·R + 40·P + 15·E.</summary>
public sealed record ScoreContributionsDto(decimal Required, decimal Preferred, decimal Experience);

/// <summary>Unrounded baseline components; <c>contributions</c> are B's points (0–100) and sum to <c>structuredScore</c>
/// (to the last decimal digit for repeating fractions).</summary>
public sealed record ScoreComponentsDto(
    decimal Required,
    decimal Preferred,
    decimal Experience,
    decimal TargetYears,
    decimal? TotalYears,
    ScoreContributionsDto Contributions);

/// <summary>Semantic detail: pgvector cosine distance d, similarity c = 1 − d and S = clamp((c+1)/2, 0, 1); <c>points</c> = 100·S.</summary>
public sealed record SemanticDetailDto(double CosineDistance, double CosineSimilarity, double Score, double Points);

/// <summary>Hybrid detail on the 0–100 scale: <c>structuredPoints</c> = 60·B, <c>semanticPoints</c> = 40·S, <c>score</c> = 100·H.
/// These are hybrid contributions, distinct from the baseline <c>components.contributions</c>.</summary>
public sealed record HybridDetailDto(decimal StructuredWeight, decimal SemanticWeight, decimal StructuredPoints, decimal SemanticPoints, decimal Score);

/// <summary>Actual ranks of this employee in each strategy over the complete eligible pool (not only the returned top K).</summary>
public sealed record FullPoolRanksDto(int Baseline, int? Semantic, int? Hybrid, int PoolSize);

/// <summary>
/// One ranked employee. <c>score</c> is the score of the strategy that produced the list: 100·B (baseline), 100·S
/// (semantic) or 100·H (hybrid). <c>structuredScore</c> is always 100·B; <c>semanticScore</c> is 100·S when available.
/// </summary>
public sealed record MatchResultDto(
    Guid EmployeeId,
    string DisplayName,
    int Rank,
    decimal Score,
    decimal StructuredScore,
    double? SemanticScore,
    IReadOnlyList<SkillRefDto> MatchedRequired,
    IReadOnlyList<SkillRefDto> MatchedPreferred,
    IReadOnlyList<SkillRefDto> MissingPreferred,
    decimal ExperienceFactor,
    ScoreComponentsDto Components,
    int TieSize,
    string Availability,
    string Explanation,
    IReadOnlyList<string> Limitations,
    IReadOnlyList<MatchEvidenceDto> Evidence,
    SemanticDetailDto? Semantic,
    HybridDetailDto? Hybrid,
    FullPoolRanksDto Ranks);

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

/// <summary>Timing in milliseconds. <c>embeddingMs</c> covers cache checks and any generation (cold);
/// <c>retrievalMs</c> covers the snapshot's vector verification and exact SQL cosine query; null for baseline.</summary>
public sealed record MatchTimingDto(decimal TotalMs, decimal ScoringMs, decimal? EmbeddingMs = null, decimal? RetrievalMs = null);

public sealed record EmbeddingFailureDto(string EntityType, Guid EntityId, string Category);

/// <summary>
/// Embedding work for this request. <c>generated</c>/<c>reused</c>/<c>failed</c> count vectors; <c>generationRequests</c>
/// counts <c>/api/embed</c> calls and <c>identityRequests</c> counts model-identity (<c>/api/tags</c>) lookups.
/// <c>promptEvalCountTotal</c> is Ollama's aggregate token count across requests, if reported.
/// </summary>
public sealed record EmbeddingRunDto(
    string Model,
    string ModelDigest,
    string TemplateVersion,
    int Dimensions,
    int Generated,
    int Reused,
    int Failed,
    int GenerationRequests,
    int IdentityRequests,
    long? PromptEvalCountTotal,
    bool SnapshotRetried,
    IReadOnlyList<EmbeddingFailureDto> Failures,
    string? Note);

/// <summary>One compare column. <c>status</c> is ok, noEligibleCandidates or unavailable (then <c>results</c> is empty).</summary>
public sealed record StrategyColumnDto(string Strategy, string Status, IReadOnlyList<string> Warnings, IReadOnlyList<MatchResultDto> Results);

public sealed record CompareColumnsDto(StrategyColumnDto Baseline, StrategyColumnDto Hybrid, StrategyColumnDto Semantic);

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
    IReadOnlyList<MatchResultDto> Results,
    EmbeddingRunDto? Embedding = null,
    CompareColumnsDto? Columns = null);

public sealed record StrategyOptionDto(string Name, bool Available, string? Note);

public sealed record HeldOutGuardDto(bool Enabled, string Status, string? Error, IReadOnlyList<Guid> LockedProjectIds);

/// <summary>Configured embedding identity plus the cached startup verification (no Ollama call is made for options).</summary>
public sealed record EmbeddingOptionsDto(string Model, string ModelDigest, string TemplateVersion, int Dimensions, decimal StructuredWeight, string VerificationStatus, DateTimeOffset? VerifiedAt);

public sealed record MatchOptionsDto(
    string ScoringVersion,
    string EligibilityVersion,
    int DefaultTopK,
    int MaxTopK,
    IReadOnlyList<StrategyOptionDto> Strategies,
    HeldOutGuardDto HeldOutGuard,
    EmbeddingOptionsDto? Embedding = null);
