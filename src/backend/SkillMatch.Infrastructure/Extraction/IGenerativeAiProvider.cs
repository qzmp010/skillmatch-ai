namespace SkillMatch.Infrastructure.Extraction;

/// <summary>Sanitized provider failure categories. They are also the API error <c>code</c>s; raw provider text is never exposed.</summary>
public static class ProviderFailures
{
    public const string AuthFailed = "providerAuthFailed";
    public const string RateLimited = "providerRateLimited";
    public const string Unavailable = "providerUnavailable";
    public const string RequestRejected = "providerRequestRejected";
    public const string UnexpectedResponse = "providerUnexpectedResponse";
    public const string Timeout = "providerTimeout";
    public const string ModelMismatch = "modelMismatch";
    public const string ModelRefused = "modelRefused";
    public const string OutputTruncated = "outputTruncated";
    public const string InvalidModelOutput = "invalidModelOutput";
}

/// <summary>Token usage reported by the provider. Output tokens include billed thinking tokens.</summary>
public sealed record ProviderUsage(long InputTokens, long OutputTokens, long? CacheReadInputTokens, long? CacheCreationInputTokens);

/// <summary>
/// Result of exactly one provider attempt. <see cref="OutputText"/> is the single structured JSON text block (never
/// thinking content) and is set only on success. <see cref="Usage"/> is set whenever the provider reported it,
/// including refusals, truncation and invalid output; null means the charge is unknown, not zero.
/// </summary>
public sealed record ProviderOutcome(
    string? OutputText,
    string? Failure,
    ProviderUsage? Usage,
    string? ResponseModel,
    string? RequestId,
    string? StopReason,
    int? HttpStatus,
    int? RetryAfterSeconds,
    long ProviderMs);

/// <summary>
/// Generative AI provider abstraction (ARCHITECTURE). SM-05 implements skill extraction only; explanations stay
/// deferred (D26). Implementations make one attempt per call with no automatic retry, send only the mode and the
/// source text, and enable no tools. Test doubles exist only in test projects.
/// </summary>
public interface IGenerativeAiProvider
{
    /// <summary>Provider name reported in responses (for example <c>anthropic</c>).</summary>
    string Name { get; }

    /// <summary>
    /// One extraction attempt. Throws <see cref="OperationCanceledException"/> only when <paramref name="cancellationToken"/>
    /// is cancelled (caller abort or the caller's overall deadline); the per-attempt timeout is a <see cref="ProviderFailures.Timeout"/> outcome.
    /// </summary>
    Task<ProviderOutcome> ExtractSkillsAsync(string mode, string sourceText, CancellationToken cancellationToken);
}
