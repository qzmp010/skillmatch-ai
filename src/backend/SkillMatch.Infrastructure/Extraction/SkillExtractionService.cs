using System.Diagnostics;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Options;
using SkillMatch.Core.Extraction;
using SkillMatch.Core.Validation;
using SkillMatch.Infrastructure.Catalog;
using SkillMatch.Infrastructure.Configuration;
using SkillMatch.Infrastructure.Matching;

namespace SkillMatch.Infrastructure.Extraction;

/// <summary>
/// Suggestion-only skill extraction (FR-08..FR-10). Order: validate input → held-out guard (projects) → configuration →
/// concurrency gate → hourly attempt cap → one provider attempt under the overall deadline → strict parse →
/// deterministic validation and exact catalog resolution → response. It never writes to the database and never
/// creates skills or aliases; prompts, source text and raw responses are not stored or logged.
/// </summary>
public sealed class SkillExtractionService(
    IGenerativeAiProvider provider,
    ExtractionGate gate,
    HeldOutProjectGuard guard,
    SkillCatalogService catalog,
    IOptions<AnthropicOptions> options)
{
    public const int MaxPossibleMatches = 5;

    public const string DataNotice = "Extraction sends only the selected source text to Anthropic's API. Use synthetic data only.";

    private readonly AnthropicOptions _options = options.Value;

    public ExtractionStatusDto GetStatus() => new(
        _options.IsConfigured,
        provider.Name,
        string.IsNullOrWhiteSpace(_options.Model) ? null : _options.Model,
        ExtractionPrompt.Version,
        ExtractionPrompt.MaxSourceLength,
        ExtractionPrompt.MaxSuggestions,
        _options.MaxAttemptsPerHour,
        gate.AttemptsInLastHour,
        DataNotice);

    public async Task<ExtractionResult> ExtractAsync(ExtractionRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var total = Stopwatch.StartNew();
        var errors = Validate(request);
        if (!errors.IsValid)
        {
            return new ExtractionResult(null, errors.ToDictionary(), null);
        }

        var mode = request.Type!;
        var text = request.Text!;
        if (mode == ExtractionModes.Project)
        {
            // Fail closed: an invalid guard refuses every project extraction, with or without a project ID.
            if (!guard.IsValid)
            {
                return Failed(503, ExtractionErrorCodes.HeldOutGuardUnavailable,
                    "Project extraction is unavailable: the held-out evaluation guard configuration is invalid (fail closed).");
            }

            if (request.ProjectId is { } projectId && guard.Check(projectId) == HeldOutDecision.Locked)
            {
                return Failed(409, ExtractionErrorCodes.HeldOutProjectLocked,
                    "This is a held-out test project. Skill extraction is locked to keep the evaluation independent.");
            }
        }

        if (!_options.IsConfigured)
        {
            return Failed(503, ExtractionErrorCodes.Unavailable,
                "Skill extraction is not configured (no Anthropic API key or model). Add skills manually.");
        }

        if (!gate.TryEnter())
        {
            return Failed(429, ExtractionErrorCodes.Busy, "Another extraction is running. Try again when it finishes.");
        }

        try
        {
            if (!gate.TryReserveAttempt(out var retryAfter))
            {
                return Failed(429, ExtractionErrorCodes.RateCapped,
                    $"The hourly limit of {_options.MaxAttemptsPerHour} provider attempts for this API process is reached.", retryAfter);
            }

            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            deadline.CancelAfter(TimeSpan.FromSeconds(_options.DeadlineSeconds));
            ProviderOutcome outcome;
            try
            {
                outcome = await provider.ExtractSkillsAsync(mode, text, deadline.Token);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return Failed(504, ProviderFailures.Timeout, "The extraction did not finish within the overall deadline.",
                    cost: CostEstimator.Estimate(null, _options.Model, _options.Pricing));
            }

            var usage = outcome.Usage is { } u ? new UsageDto(u.InputTokens, u.OutputTokens, u.CacheReadInputTokens, u.CacheCreationInputTokens) : null;
            // A mismatched model is priced only under its own ID (usually unavailable), never at the configured model's rates.
            var pricedModel = outcome.Failure == ProviderFailures.ModelMismatch ? outcome.ResponseModel : outcome.ResponseModel ?? _options.Model;
            var cost = CostEstimator.Estimate(outcome.Usage, pricedModel, _options.Pricing);
            if (outcome.Failure is { } failure)
            {
                return ProviderFailed(failure, outcome.RetryAfterSeconds, usage, cost);
            }

            var parsed = ExtractionResponseParser.Parse(outcome.OutputText);
            if (!parsed.IsValid)
            {
                return ProviderFailed(ProviderFailures.InvalidModelOutput, null, usage, cost);
            }

            try
            {
                var validation = await SuggestionValidator.ValidateAsync(mode, text, parsed.Suggestions!, catalog.ResolveExactAsync, deadline.Token);
                var suggestions = new List<SuggestionDto>(validation.Suggestions.Count);
                foreach (var s in validation.Suggestions)
                {
                    IReadOnlyList<SkillDto> possible = [];
                    if (s.Skill is null)
                    {
                        var search = await catalog.SearchAsync(s.Name, deadline.Token);
                        possible = search.Value?.Take(MaxPossibleMatches).ToList() ?? [];
                    }

                    suggestions.Add(new SuggestionDto($"s{suggestions.Count + 1}", s.Name, s.Evidence, s.Match, s.Skill?.Id, s.Skill?.CanonicalName,
                        s.Skill?.Aliases ?? [], possible, s.Kind));
                }

                return new ExtractionResult(new ExtractionResponse(mode, suggestions, validation.Warnings, provider.Name, outcome.ResponseModel!,
                    ExtractionPrompt.Version, SourceHash(text), usage, cost, new TimingDto(total.ElapsedMilliseconds, outcome.ProviderMs), outcome.RequestId), null, null);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                // The provider answered (usage known) but catalog resolution ran past the overall deadline.
                return Failed(504, ProviderFailures.Timeout, "The extraction did not finish within the overall deadline.", usage: usage, cost: cost);
            }
        }
        finally
        {
            gate.Exit();
        }
    }

    public static string SourceHash(string text) => "sha256:" + Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));

    private static ValidationErrors Validate(ExtractionRequest request)
    {
        var errors = new ValidationErrors();
        errors.OneOf("type", request.Type, ExtractionModes.All, required: true);
        errors.RequiredText("text", request.Text, ExtractionPrompt.MaxSourceLength);
        if (request.ProjectId is not null && request.Type != ExtractionModes.Project)
        {
            errors.Add("projectId", "projectId is only allowed for project extraction.");
        }

        if (request.ProjectId == Guid.Empty)
        {
            errors.Add("projectId", "projectId must not be empty.");
        }

        return errors;
    }

    private static ExtractionResult ProviderFailed(string code, int? retryAfter, UsageDto? usage, CostDto cost)
    {
        var (status, message) = code switch
        {
            ProviderFailures.AuthFailed => (502, "The Anthropic API rejected the configured credentials. Check the API key (see README)."),
            ProviderFailures.RateLimited => (503, "The Anthropic API is rate limiting requests. Try again later."),
            ProviderFailures.Unavailable => (502, "The Anthropic API is unavailable or overloaded. Try again later."),
            ProviderFailures.RequestRejected => (502, "The Anthropic API rejected the request (for example an unknown model or unsupported option)."),
            ProviderFailures.Timeout => (504, "The Anthropic API did not answer in time."),
            ProviderFailures.ModelMismatch => (502, "The response came from a model other than the configured one and was discarded."),
            ProviderFailures.ModelRefused => (502, "The model declined this request. No suggestions; add skills manually or change the text."),
            ProviderFailures.OutputTruncated => (502, "The model output was cut off before it was complete and was discarded."),
            ProviderFailures.InvalidModelOutput => (502, "The model output did not match the required structure and was discarded."),
            _ => (502, "The Anthropic API returned an unexpected response."),
        };
        return Failed(status, code, message, retryAfter, usage, cost);
    }

    private static ExtractionResult Failed(int status, string code, string message, int? retryAfter = null, UsageDto? usage = null, CostDto? cost = null) =>
        new(null, null, new ExtractionFailure(status, code, message, retryAfter, usage, cost));
}
