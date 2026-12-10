using System.Text.RegularExpressions;

namespace SkillMatch.Core.Evaluation;

/// <summary>
/// Experimental freeze manifest (<c>freeze-v1</c>, EVALUATION_PLAN "Freeze"; D86–D88). Written by
/// <c>skillmatch evaluate freeze</c> at the committed implementation C and committed alone as commit F. Every
/// field is re-verified by the runner before any held-out project vector is generated or any held-out ranking runs.
/// Contains no grades, scores, ranks or secrets.
/// </summary>
public sealed record FreezeManifest(
    string Format,
    string ExperimentVersion,
    DateTimeOffset CreatedAt,
    FreezeImplementation Implementation,
    FreezeData Data,
    FreezeMatching Matching,
    FreezeEmbedding Embedding,
    FreezeMetrics Metrics,
    FreezeDatabase Database,
    IReadOnlyList<FreezeConfigValue> EffectiveConfiguration,
    IReadOnlyList<FreezeFileHash> ExperimentFiles,
    FreezeEnvironment Environment)
{
    public const string CurrentFormat = "freeze-v1";
    public const string CurrentExperimentVersion = "experiment-v1";
    public const string RelativePath = "data/evaluation/v1/freeze-manifest.json";
}

/// <summary>Implementation identity. <see cref="Commit"/> is C; <see cref="Tree"/> is C's git tree; the build commit is
/// the commit embedded in the CLI assembly that wrote the manifest (must equal C).</summary>
public sealed record FreezeImplementation(string Commit, string Tree, string BuildCommit, string RunnerVersion, string MetricsVersion);

public sealed record FreezeData(
    string DatasetVersion,
    string DatasetSha256,
    int Employees,
    int Projects,
    int Skills,
    int Aliases,
    string LabelsFormat,
    string LabelsSha256,
    int ReviewedEligibleLabels,
    int ReviewedIneligibleSampleLabels,
    string SplitSha256,
    IReadOnlyList<Guid> DevProjectIds,
    IReadOnlyList<Guid> TestProjectIds,
    string IneligibleSampleSha256,
    string IneligibleSampleSeed,
    int IneligibleSampleSize);

public sealed record FreezeMatching(
    string EligibilityVersion,
    string ScoringVersion,
    decimal RequiredWeight,
    decimal PreferredWeight,
    decimal ExperienceWeight,
    decimal DefaultTargetYears,
    decimal StructuredWeight,
    decimal SemanticWeight,
    string SemanticFormula,
    string TiePolicy);

public sealed record FreezeEmbedding(
    string ModelId,
    string ModelDigest,
    int Dimensions,
    string TemplateVersion,
    string DocumentPrefix,
    string QueryPrefix,
    bool Truncate,
    int EmployeeVectors,
    string EmployeeVectorSetSha256,
    int DevProjectVectors,
    string DevProjectVectorSetSha256,
    int HeldOutProjectVectors);

public sealed record FreezeMetrics(
    string Version,
    int K,
    int RelevantGrade,
    string Gain,
    string Policies,
    string TieAwareMethod,
    int WarmRepetitions,
    string LatencyMethod);

public sealed record FreezeDatabase(string Name, string ServerVersion, string VectorExtensionVersion, string StrictVerification);

/// <summary>An experiment-affecting configuration key with its effective value. Secret-bearing keys are never listed.</summary>
public sealed record FreezeConfigValue(string Key, string? Value);

public sealed record FreezeFileHash(string Path, string Sha256);

public sealed record FreezeEnvironment(
    string DotnetRuntime,
    string Os,
    string Architecture,
    int ProcessorCount,
    IReadOnlyList<FreezeConfigValue> Packages,
    string? OllamaVersion);

/// <summary>Constants recorded in, and re-verified from, the manifest.</summary>
public static partial class EvaluationProtocol
{
    public const string RunnerVersion = "eval-runner-v1";
    public const int WarmRepetitions = 5;
    public const string SemanticFormula = "S = clamp((cosineSimilarity + 1) / 2, 0, 1), cosineSimilarity = 1 - pgvector cosine distance";
    public const string TiePolicy = "exact comparison keys (baseline: exact B; hybrid: exact H = 3/5 B + 2/5 S; semantic: S as double), then canonical UUID ascending";
    public const string Gain = "2^grade - 1";

    public const string Policies =
        "P@5 denominator fixed at 5 (missing slots non-relevant); R@5 undefined when the eligible pool has no relevant candidate; " +
        "NDCG@5 undefined when IDCG = 0 (IDCG from the eligible pool); undefined values are excluded from macro averages with explicit denominators; " +
        "a held-out project is in the primary metrics only with a non-empty eligible pool fully covered by reviewed labels; " +
        "an unjudged eligible candidate or a pool that differs from the label pool fails the formal run; " +
        "sampled ineligible judgments are reported separately as n of m sampled and never enter relevance denominators.";

    public const string TieAwareMethod =
        "Expected P/R/NDCG@5 over uniformly random orderings within each tie group: each position occupied by a group receives the group's mean gain and mean relevance; tie groups straddling rank 5 are listed.";

    public const string DevSplit = "dev";
    public const string TestSplit = "test";

    /// <summary>Run kinds. A reproduction reuses verified frozen vectors and is never an independent cold-generation experiment.</summary>
    public const string KindFormal = "formal";
    public const string KindReproduction = "reproduction";
    public const string KindDevelopment = "development";

    public const string StatusCompleted = "completed";
    public const string StatusFailed = "failed";

    /// <summary>Run IDs: <c>yyyyMMddTHHmmssZ-{split}-{kind}-{12 hex}</c>. Used for folder names and the read-only API.</summary>
    [GeneratedRegex("^[0-9]{8}T[0-9]{6}Z-(dev|test)-(formal|reproduction|development)-[0-9a-f]{12}$", RegexOptions.CultureInvariant)]
    public static partial Regex RunIdPattern();

    public static string NewRunId(DateTimeOffset utc, string split, string kind, string commit) =>
        $"{utc.UtcDateTime:yyyyMMdd'T'HHmmss'Z'}-{split}-{kind}-{commit[..12]}";
}
