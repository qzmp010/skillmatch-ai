using System.ComponentModel.DataAnnotations;

namespace SkillMatch.Infrastructure.Configuration;

/// <summary>
/// Claude API settings (SM-05, D20/D21). <see cref="ApiKey"/> comes only from .NET user-secrets
/// (<c>Anthropic:ApiKey</c>) and is never logged, returned or sent anywhere except <see cref="Endpoint"/>.
/// A missing key never prevents startup: extraction then reports itself unavailable. Health checks never call Claude.
/// </summary>
public sealed class AnthropicOptions
{
    public const string SectionName = "Anthropic";

    /// <summary>The only destination for authenticated requests (fixed in code; not configurable).</summary>
    public const string Endpoint = "https://api.anthropic.com/v1/messages";

    public string? ApiKey { get; set; }

    /// <summary>Exact model ID (no alias). Default chosen in the SM-05 review: Claude Haiku 5.5.</summary>
    public string? Model { get; set; }

    /// <summary>Messages API version header (<c>anthropic-version</c>).</summary>
    [Required]
    [RegularExpression(@"^\d{4}-\d{2}-\d{2}$")]
    public string ApiVersion { get; set; } = "2026-10-21";

    /// <summary><c>max_tokens</c>; adaptive thinking counts toward it.</summary>
    [Range(256, 16_000)]
    public int MaxOutputTokens { get; set; } = 4_096;

    /// <summary><c>output_config.effort</c>.</summary>
    [AllowedValues("low", "medium", "high")]
    public string Effort { get; set; } = "low";

    /// <summary>Timeout of the single provider attempt.</summary>
    [Range(1, 120)]
    public int TimeoutSeconds { get; set; } = 45;

    /// <summary>Overall deadline of one extraction request (provider call plus validation and catalog lookups).</summary>
    [Range(1, 300)]
    public int DeadlineSeconds { get; set; } = 60;

    /// <summary>Outbound provider attempts allowed per rolling hour, per API process (in memory; resets on restart).</summary>
    [Range(1, 1_000)]
    public int MaxAttemptsPerHour { get; set; } = 20;

    /// <summary>Dated price list per exact model ID, used only for cost estimates (never billing).</summary>
    public Dictionary<string, ModelPricing> Pricing { get; set; } = new(StringComparer.Ordinal);

    public bool IsConfigured => !string.IsNullOrWhiteSpace(ApiKey) && !string.IsNullOrWhiteSpace(Model);

    public override string ToString() => $"AnthropicOptions(Configured={IsConfigured}, Model={Model ?? "(unset)"})";
}

/// <summary>Standard per-million-token prices for one model. <see cref="MaxPromptTokens"/> is the largest prompt this
/// rate card applies to; above it (or with cache tokens) the estimate is reported as unavailable.</summary>
public sealed class ModelPricing
{
    public decimal InputUsdPerMTok { get; set; }

    public decimal OutputUsdPerMTok { get; set; }

    public long MaxPromptTokens { get; set; }

    public string Source { get; set; } = string.Empty;

    public string AsOf { get; set; } = string.Empty;
}
