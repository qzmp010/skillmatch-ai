using SkillMatch.Infrastructure.Configuration;

namespace SkillMatch.Infrastructure.Extraction;

/// <summary>Estimates the cost of one attempt from reported usage and the dated price list of the model that answered.</summary>
public static class CostEstimator
{
    public const string Note = "Estimate from reported tokens and published standard prices; not Anthropic billing. Check the Anthropic Console for actual charges.";

    public static CostDto Estimate(ProviderUsage? usage, string? model, IReadOnlyDictionary<string, ModelPricing> pricing)
    {
        ArgumentNullException.ThrowIfNull(pricing);
        if (usage is null)
        {
            return new CostDto("unknown", null, model, null, null, "No usage was reported for this attempt; a charge may still have occurred. " + Note);
        }

        if (model is null || !pricing.TryGetValue(model, out var price))
        {
            return new CostDto("unavailable", null, model, null, null, "No price is configured for this model, so no estimate is given. " + Note);
        }

        var promptTokens = usage.InputTokens + (usage.CacheReadInputTokens ?? 0) + (usage.CacheCreationInputTokens ?? 0);
        if ((usage.CacheReadInputTokens ?? 0) > 0 || (usage.CacheCreationInputTokens ?? 0) > 0 || promptTokens > price.MaxPromptTokens)
        {
            return new CostDto("unavailable", null, model, price.Source, price.AsOf, "Cache tokens or a prompt above the configured rate card's limit; no estimate is given. " + Note);
        }

        var usd = ((usage.InputTokens * price.InputUsdPerMTok) + (usage.OutputTokens * price.OutputUsdPerMTok)) / 1_000_000m;
        return new CostDto("estimated", decimal.Round(usd, 6, MidpointRounding.AwayFromZero), model, price.Source, price.AsOf, Note);
    }
}
