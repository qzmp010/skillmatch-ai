namespace SkillMatch.Core.Evaluation;

/// <summary>
/// <c>summary.json</c> of one evaluation run (<c>eval-summary-v1</c>; D15, D89). Written once, atomically, into a new
/// folder under <c>artifacts/evaluation/</c>; never overwritten. A failed run has <see cref="Status"/> = failed,
/// lists its failures and carries no aggregate metrics. Deterministic ranking contents are hashed separately from
/// timestamps and timings (<see cref="RankingsSha256"/>).
/// </summary>
public sealed record EvaluationSummary(
    string Format,
    string RunId,
    string Kind,
    string Split,
    string Status,
    DateTimeOffset StartedAt,
    DateTimeOffset FinishedAt,
    RunIdentity Identity,
    RunConfiguration Configuration,
    RunDataset Dataset,
    IReadOnlyList<ProjectEvaluation> Projects,
    AggregateResults? Aggregate,
    TimingSummary? Timing,
    EmbeddingProvenance? Embeddings,
    IReadOnlyList<string> Failures,
    IReadOnlyList<string> Notes,
    string? RankingsSha256,
    FreezeEnvironment Environment)
{
    public const string CurrentFormat = "eval-summary-v1";
}

/// <summary>Commit identities. For a held-out run: C (implementation), F (freeze manifest commit) and the manifest hash.</summary>
public sealed record RunIdentity(
    string HeadCommit,
    string BuildCommit,
    string? ImplementationCommit,
    string? FreezeCommit,
    string? ManifestSha256,
    string? ReproducesRunId);

public sealed record RunConfiguration(
    string EligibilityVersion,
    string ScoringVersion,
    string MetricsVersion,
    string RunnerVersion,
    int K,
    int RelevantGrade,
    decimal StructuredWeight,
    decimal SemanticWeight,
    string ModelId,
    string ModelDigest,
    string TemplateVersion,
    int Dimensions,
    int WarmRepetitions,
    string Database,
    IReadOnlyList<string> EffectiveWeights);

public sealed record RunDataset(
    string Version,
    string Sha256,
    int Employees,
    int Projects,
    string LabelsSha256,
    string SplitSha256,
    string IneligibleSampleSha256);

public sealed record ProjectEvaluation(
    Guid ProjectId,
    string Key,
    string Name,
    string Split,
    int CandidateCount,
    int EligibleCount,
    int ExcludedCount,
    decimal? MinimumYears,
    bool ExperienceSaturated,
    int ReviewedEligibleLabels,
    bool CoverageComplete,
    bool InPrimaryMetrics,
    string? ExclusionReason,
    IReadOnlyList<StrategyEvaluation> Strategies,
    IneligibleSampleFinding? IneligibleSample,
    SemanticSpread? SemanticSpread);

/// <summary>
/// One strategy's result on one project. Tie statistics come from the ranking alone; metric values are null when the
/// project is unlabeled (development) or excluded.
/// </summary>
public sealed record StrategyEvaluation(
    string Strategy,
    IReadOnlyList<Guid> TopK,
    int TieGroupCount,
    int TiedCandidates,
    IReadOnlyList<TieGroup> StraddlingGroups,
    int RequiredSkillViolations,
    MetricValues? Deterministic,
    ExpectedMetricValues? Expected);

/// <summary>Sampled ineligible finding: <see cref="GradedRelevant"/> of <see cref="Sampled"/> sampled; never a population rate.</summary>
public sealed record IneligibleSampleFinding(int Sampled, int GradedRelevant, int StillIneligible);

public sealed record SemanticSpread(double MinS, double MedianS, double MaxS);

public sealed record AggregateResults(
    int PrimaryProjects,
    IReadOnlyList<Guid> PrimaryProjectIds,
    IReadOnlyList<StrategyAggregate> Strategies,
    IReadOnlyList<MetricDifference> HybridMinusBaseline,
    IReadOnlyList<MetricDifference> HybridMinusExpectedBaseline,
    int RequiredSkillViolations,
    int ResultsReturned,
    int IneligibleSampled,
    int IneligibleSampledGradedRelevant,
    BaselineTieSummary BaselineTies);

public sealed record StrategyAggregate(
    string Strategy,
    MacroValue PrecisionAtK,
    MacroValue RecallAtK,
    MacroValue NdcgAtK,
    MacroValue ExpectedPrecisionAtK,
    MacroValue ExpectedRecallAtK,
    MacroValue ExpectedNdcgAtK);

public sealed record MetricDifference(string Metric, DifferenceSummary Summary);

public sealed record BaselineTieSummary(int ProjectsWithTies, int ProjectsWithStraddlingTie, int TiedCandidates, int EligibleCandidates);

/// <summary>Latency over <see cref="Samples"/> warm measurements from <see cref="Projects"/> projects.</summary>
public sealed record LatencyStat(int Projects, int Samples, double MedianMs, double P95Ms, double MinMs, double MaxMs);

/// <summary>
/// Timing (Stopwatch, milliseconds). Baseline and combined semantic+hybrid computations are measured separately over the
/// warm repetitions; the semantic+hybrid figure is split into embedding-cache verification, retrieval and scoring.
/// <see cref="Baseline"/> covers all projects; semantic+hybrid excludes zero-eligible projects, so
/// <see cref="BaselineMatched"/> gives the baseline over exactly the projects in the semantic+hybrid statistics (D92).
/// Cold held-out query generation (initial formal run only) is reported per project and never mixed with warm samples.
/// </summary>
public sealed record TimingSummary(
    string Method,
    int WarmRepetitions,
    LatencyStat Baseline,
    LatencyStat? BaselineMatched,
    LatencyStat? SemanticHybridTotal,
    LatencyStat? SemanticHybridEmbeddingCheck,
    LatencyStat? SemanticHybridRetrieval,
    LatencyStat? SemanticHybridScoring,
    IReadOnlyList<ColdQueryTiming> ColdQueryGeneration);

public sealed record ColdQueryTiming(Guid ProjectId, double TotalMs, double EmbeddingMs, int GenerationRequests, int IdentityRequests);

/// <summary>Embedding provenance of the vectors used. Fingerprint = SHA-256 of the float32 little-endian vector bytes.</summary>
public sealed record EmbeddingProvenance(
    string Policy,
    string ModelId,
    string ModelDigest,
    string TemplateVersion,
    int Dimensions,
    int EmployeeVectors,
    string EmployeeVectorSetSha256,
    IReadOnlyList<VectorRecord> ProjectVectors,
    int GenerationRequests,
    int IdentityRequests,
    int Generated,
    int Reused);

public sealed record VectorRecord(string EntityType, Guid EntityId, string Role, string InputHash, int Dimensions, bool Valid, string Fingerprint, string Origin);
