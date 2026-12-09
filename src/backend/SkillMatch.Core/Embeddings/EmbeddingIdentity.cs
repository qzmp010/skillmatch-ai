namespace SkillMatch.Core.Embeddings;

/// <summary>The configured embedding identity: model, full digest, template version and dimensions.</summary>
public sealed record EmbeddingIdentity(string ModelId, string ModelDigest, string TemplateVersion, int Dimensions)
{
    /// <summary>Lowercase hex without the <c>sha256:</c> prefix, for comparing digests from different sources.</summary>
    public static string NormalizeDigest(string? digest)
    {
        var value = (digest ?? string.Empty).Trim().ToLowerInvariant();
        return value.StartsWith("sha256:", StringComparison.Ordinal) ? value["sha256:".Length..] : value;
    }

    public bool DigestEquals(string? other) =>
        NormalizeDigest(ModelDigest).Length > 0 && NormalizeDigest(ModelDigest) == NormalizeDigest(other);
}

/// <summary>Metadata and vector of one stored embedding row.</summary>
public sealed record StoredEmbedding(
    string ModelId,
    string ModelDigest,
    string TemplateVersion,
    string PromptRole,
    int Dimensions,
    string InputHash,
    float[] Vector);

public enum EmbeddingState
{
    Current,
    Missing,
    Stale,
    Invalid,
}

/// <summary>Why a stored embedding cannot be used.</summary>
public sealed record EmbeddingCheck(EmbeddingState State, string? Reason)
{
    public bool IsUsable => State == EmbeddingState.Current;
}

/// <summary>
/// Decides whether a stored embedding may be used (AI_MATCHING_SPEC "Staleness" and "Validation"). A row is
/// usable only if its input hash, model, digest, template, prompt role and dimensions all match the current
/// canonical input and configuration, <b>and</b> the stored vector itself passes <see cref="VectorValidation"/>.
/// </summary>
public static class EmbeddingCurrency
{
    public static EmbeddingCheck Check(StoredEmbedding? stored, CanonicalEmbeddingInput expected, EmbeddingIdentity identity)
    {
        ArgumentNullException.ThrowIfNull(expected);
        ArgumentNullException.ThrowIfNull(identity);
        if (stored is null)
        {
            return new EmbeddingCheck(EmbeddingState.Missing, "missing");
        }

        string? reason =
            !string.Equals(stored.InputHash, expected.InputHash, StringComparison.Ordinal) ? "inputHash"
            : !string.Equals(stored.ModelId, identity.ModelId, StringComparison.Ordinal) ? "model"
            : !identity.DigestEquals(stored.ModelDigest) ? "modelDigest"
            : !string.Equals(stored.TemplateVersion, identity.TemplateVersion, StringComparison.Ordinal) ? "templateVersion"
            : !string.Equals(stored.PromptRole, expected.Role, StringComparison.Ordinal) ? "promptRole"
            : stored.Dimensions != identity.Dimensions ? "dimensions"
            : null;
        if (reason is not null)
        {
            return new EmbeddingCheck(EmbeddingState.Stale, reason);
        }

        var rejection = VectorValidation.Validate(stored.Vector, identity.Dimensions);
        return rejection == VectorRejection.None
            ? new EmbeddingCheck(EmbeddingState.Current, null)
            : new EmbeddingCheck(EmbeddingState.Invalid, "InvalidVector:" + rejection);
    }
}
