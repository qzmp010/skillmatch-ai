using SkillMatch.Core.Extraction;
using SkillMatch.Infrastructure.Catalog;

namespace SkillMatch.Infrastructure.Extraction;

/// <summary>
/// <c>POST /api/ai/extract-skills</c> body. <c>type</c> is employee or project; <c>text</c> is the employee experience
/// text or the project description (C1), at most 4,000 characters. <c>projectId</c> (optional, projects only) identifies
/// an existing project so the held-out guard can refuse held-out test projects before any provider call.
/// </summary>
public sealed record ExtractionRequest(string? Type, string? Text, Guid? ProjectId);

public sealed record UsageDto(long InputTokens, long OutputTokens, long? CacheReadInputTokens, long? CacheCreationInputTokens);

/// <summary>
/// Cost estimate. <c>status</c>: <c>estimated</c> (from reported tokens and the dated price list), <c>unavailable</c>
/// (tokens known but no applicable price for that model or rate card), or <c>unknown</c> (no usage was reported, for
/// example after a timeout; a charge may still have occurred). Never Anthropic billing.
/// </summary>
public sealed record CostDto(string Status, decimal? EstimatedUsd, string? PricingModel, string? PricingSource, string? PricingAsOf, string Note);

public sealed record TimingDto(long TotalMs, long? ProviderMs);

/// <summary>One validated suggestion. Nothing is persisted; the person accepts, edits or rejects it in the form.</summary>
public sealed record SuggestionDto(
    string Id,
    string Name,
    string Evidence,
    string Match,
    Guid? CanonicalSkillId,
    string? CanonicalName,
    IReadOnlyList<string> CanonicalAliases,
    IReadOnlyList<SkillDto> PossibleMatches,
    string? Kind);

/// <summary>Extraction result (API_SPEC fields <c>suggestions</c>, <c>warnings</c>, <c>provider</c>, <c>model</c>, plus additive metadata, C2).</summary>
public sealed record ExtractionResponse(
    string Type,
    IReadOnlyList<SuggestionDto> Suggestions,
    IReadOnlyList<SuggestionWarning> Warnings,
    string Provider,
    string Model,
    string PromptVersion,
    string SourceHash,
    UsageDto? Usage,
    CostDto Cost,
    TimingDto Timing,
    string? ProviderRequestId);

/// <summary>A sanitized failure: HTTP status, stable <c>code</c>, safe message, and usage/cost when known.</summary>
public sealed record ExtractionFailure(int Status, string Code, string Message, int? RetryAfterSeconds = null, UsageDto? Usage = null, CostDto? Cost = null);

public sealed record ExtractionResult(ExtractionResponse? Response, IDictionary<string, string[]>? ValidationErrors, ExtractionFailure? Failure);

/// <summary><c>GET /api/ai/status</c>: configuration and limits only. Makes no provider call.</summary>
public sealed record ExtractionStatusDto(
    bool Configured,
    string Provider,
    string? Model,
    string PromptVersion,
    int MaxSourceLength,
    int MaxSuggestions,
    int MaxAttemptsPerHour,
    int AttemptsInLastHour,
    string Notice);

/// <summary>Error codes raised by the extraction service itself (provider codes are in <see cref="ProviderFailures"/>).</summary>
public static class ExtractionErrorCodes
{
    public const string Unavailable = "extractionUnavailable";
    public const string Busy = "extractionBusy";
    public const string RateCapped = "extractionRateCapped";
    public const string HeldOutProjectLocked = "heldOutProjectLocked";
    public const string HeldOutGuardUnavailable = "heldOutGuardUnavailable";
}
