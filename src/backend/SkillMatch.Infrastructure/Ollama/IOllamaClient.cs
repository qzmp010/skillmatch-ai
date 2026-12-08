namespace SkillMatch.Infrastructure.Ollama;

/// <summary>Installed model as reported by Ollama <c>/api/tags</c>.</summary>
public sealed record OllamaModelInfo(string Name, string Digest, int? EmbeddingLength);

/// <summary>
/// Minimal Ollama client used by SM-01 health checks. The full embedding provider
/// (batches, roles, per-entity failures) is SM-04 scope.
/// </summary>
public interface IOllamaClient
{
    /// <summary>Cheap call: lists installed models (<c>GET /api/tags</c>). No embedding is computed.</summary>
    Task<IReadOnlyList<OllamaModelInfo>> ListModelsAsync(CancellationToken cancellationToken);

    /// <summary>Embeds a single input with <c>truncate: false</c> (<c>POST /api/embed</c>).</summary>
    Task<float[]> EmbedOneAsync(string input, CancellationToken cancellationToken);
}
