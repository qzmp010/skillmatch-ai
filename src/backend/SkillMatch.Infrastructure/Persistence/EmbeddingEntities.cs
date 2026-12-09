using Pgvector;

namespace SkillMatch.Infrastructure.Persistence;

/// <summary>
/// Common columns of a stored embedding (DATABASE_SCHEMA; SM-04). The row is the embedding cache: it is usable
/// only when every identity column and the input hash match the current canonical text and configuration.
/// <c>PromptEvalCount</c> is stored only when Ollama reported it for a single-input request; batch-level token
/// counts are never assigned to individual rows.
/// </summary>
public abstract class EmbeddingRow
{
    public Vector Embedding { get; set; } = null!;
    public string ModelId { get; set; } = string.Empty;
    public string ModelDigest { get; set; } = string.Empty;
    public string TemplateVersion { get; set; } = string.Empty;
    public string PromptRole { get; set; } = string.Empty;
    public int Dimensions { get; set; }
    public string InputHash { get; set; } = string.Empty;
    public int? PromptEvalCount { get; set; }

    /// <summary>When the vector was generated (UTC).</summary>
    public DateTimeOffset CreatedAt { get; set; }
}

public sealed class EmployeeEmbedding : EmbeddingRow
{
    public Guid EmployeeId { get; set; }
}

public sealed class ProjectEmbedding : EmbeddingRow
{
    public Guid ProjectId { get; set; }
}
