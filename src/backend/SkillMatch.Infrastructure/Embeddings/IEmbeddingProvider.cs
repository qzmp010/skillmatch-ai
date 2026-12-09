using System.ComponentModel.DataAnnotations;
using SkillMatch.Core.Embeddings;

namespace SkillMatch.Infrastructure.Embeddings;

/// <summary>Configuration section <c>Embedding</c> (AI_MATCHING_SPEC "Bounded, configurable batches"; approved 14i).</summary>
public sealed class EmbeddingOptions
{
    public const string SectionName = "Embedding";

    /// <summary>Inputs per <c>/api/embed</c> request.</summary>
    [Range(1, 64)]
    public int BatchSize { get; set; } = 16;

    /// <summary>Timeout of one embedding HTTP request.</summary>
    [Range(1, 300)]
    public int TimeoutSeconds { get; set; } = 30;

    /// <summary>Overall deadline for one refresh (all batches, isolation retries and identity checks).</summary>
    [Range(1, 1800)]
    public int RefreshDeadlineSeconds { get; set; } = 180;
}

/// <summary>Failure categories. Provider-wide ones stop the refresh; input-specific ones affect one item.</summary>
public static class EmbeddingFailures
{
    // Provider-wide (no item-by-item retry).
    public const string ProviderUnavailable = "ProviderUnavailable";
    public const string Timeout = "Timeout";
    public const string ModelMissing = "ModelMissing";
    public const string ModelDigestMismatch = "ModelDigestMismatch";
    public const string IdentityUnverifiable = "IdentityUnverifiable";
    public const string ModelIdentityChanged = "ModelIdentityChanged";
    public const string DeadlineExceeded = "DeadlineExceeded";

    // Input-specific or needing isolation.
    public const string InputTooLong = "InputTooLong";
    public const string ProviderError = "ProviderError";
    public const string InvalidResponse = "InvalidResponse";
    public const string CountMismatch = "CountMismatch";
    public const string InvalidVector = "InvalidVector";

    // Persistence.
    public const string SourceChanged = "SourceChanged";
}

public sealed record EmbeddingItem(string Key, string Text);

/// <summary>Per-input outcome: a validated vector or a failure category. <c>PromptEvalCount</c> is set only when the
/// request carried this single input (Ollama reports token counts per request, not per input).</summary>
public sealed record EmbeddingItemResult(string Key, float[]? Vector, string? Failure, int? PromptEvalCount);

/// <summary>
/// Result of one provider call. <c>GenerationRequests</c> counts <c>/api/embed</c> requests;
/// <c>IdentityRequests</c> counts model-identity lookups (<c>/api/tags</c>). <c>PromptEvalCountTotal</c> is the
/// aggregate reported by Ollama across requests (batch diagnostics), or null if none was reported.
/// </summary>
public sealed record EmbeddingBatchOutcome(
    IReadOnlyList<EmbeddingItemResult> Items,
    int GenerationRequests,
    int IdentityRequests,
    long? PromptEvalCountTotal,
    string? ProviderFailure);

/// <summary>
/// Embedding provider abstraction (ARCHITECTURE, FR-10). Implementations verify the pinned model identity before
/// generating and again before returning results, never truncate input, never resize vectors, and validate every
/// vector. Test doubles exist only in test projects.
/// </summary>
public interface IEmbeddingProvider
{
    /// <summary>The configured identity (no I/O).</summary>
    EmbeddingIdentity Identity { get; }

    /// <summary>Embeds the inputs. Throws <see cref="OperationCanceledException"/> only for caller cancellation.</summary>
    Task<EmbeddingBatchOutcome> EmbedAsync(IReadOnlyList<EmbeddingItem> items, CancellationToken cancellationToken);

    /// <summary>
    /// One model-identity lookup (no embedding is generated). Returns null when the pinned model is installed with the
    /// pinned digest, otherwise the failure category. Used before trusting cached vectors on warm requests.
    /// </summary>
    Task<string?> VerifyIdentityAsync(CancellationToken cancellationToken);
}
