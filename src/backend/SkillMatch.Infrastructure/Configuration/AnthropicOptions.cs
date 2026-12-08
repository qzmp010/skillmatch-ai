namespace SkillMatch.Infrastructure.Configuration;

/// <summary>
/// Claude API settings. <see cref="ApiKey"/> comes only from .NET user-secrets (D21) and is never
/// logged or returned. SM-01 only reports whether a key is configured; no API call is made (D20).
/// </summary>
public sealed class AnthropicOptions
{
    public const string SectionName = "Anthropic";

    public string? ApiKey { get; set; }

    /// <summary>Model ID, chosen in SM-05 (D20). No hardcoded "latest" alias.</summary>
    public string? Model { get; set; }

    public bool IsConfigured => !string.IsNullOrWhiteSpace(ApiKey);

    public override string ToString() => $"AnthropicOptions(Configured={IsConfigured}, Model={Model ?? "(unset)"})";
}
