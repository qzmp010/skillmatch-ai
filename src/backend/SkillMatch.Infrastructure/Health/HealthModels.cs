namespace SkillMatch.Infrastructure.Health;

public static class HealthStatus
{
    public const string Ok = "ok";
    public const string Degraded = "degraded";
    public const string Unhealthy = "unhealthy";
}

public sealed record DatabaseHealth(bool Reachable, string? VectorExtensionVersion, int? PendingMigrations, string? ErrorCategory)
{
    public bool VectorExtensionInstalled => VectorExtensionVersion is not null;
}

public sealed record OllamaHealth(
    bool Reachable,
    string Model,
    bool ModelInstalled,
    string ExpectedDigest,
    string? ActualDigest,
    bool DigestMatches,
    string? ErrorCategory);

public static class EmbeddingVerificationStatus
{
    public const string Pending = "pending";
    public const string Ok = "ok";
    public const string Failed = "failed";
}

/// <summary>Cached result of the one-off embedding probe (never recomputed by ordinary health polls).</summary>
public sealed record EmbeddingVerification(
    string Status,
    string Model,
    int ExpectedDimensions,
    int? Dimensions,
    DateTimeOffset? VerifiedAt,
    string? ErrorCategory);

public sealed record ClaudeHealth(bool Configured, string? Model);

public sealed record HealthReport(
    string Status,
    DateTimeOffset CheckedAt,
    DatabaseHealth Database,
    OllamaHealth Ollama,
    EmbeddingVerification EmbeddingVerification,
    ClaudeHealth Claude);
