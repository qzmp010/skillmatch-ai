using System.ComponentModel.DataAnnotations;

namespace SkillMatch.Infrastructure.Configuration;

/// <summary>Local Ollama embedding provider settings (D18). Non-secret.</summary>
public sealed class OllamaOptions
{
    public const string SectionName = "Ollama";

    [Required]
    public Uri BaseUrl { get; set; } = new("http://127.0.0.1:11434");

    [Required]
    public string Model { get; set; } = "embeddinggemma:latest";

    /// <summary>Pinned full model digest, e.g. <c>sha256:85462619…</c>.</summary>
    [Required]
    public string ModelDigest { get; set; } = string.Empty;

    [Range(1, 8192)]
    public int Dimensions { get; set; } = 768;

    [Range(1, 300)]
    public int TimeoutSeconds { get; set; } = 30;

    [Range(1, 60)]
    public int TagsTimeoutSeconds { get; set; } = 3;
}
