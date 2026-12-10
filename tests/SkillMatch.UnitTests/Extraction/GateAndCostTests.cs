using Microsoft.Extensions.Options;
using SkillMatch.Infrastructure.Configuration;
using SkillMatch.Infrastructure.Extraction;

namespace SkillMatch.UnitTests.Extraction;

public sealed class GateAndCostTests
{
    private sealed class ManualTime(DateTimeOffset start) : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = start;

        public override DateTimeOffset GetUtcNow() => Now;
    }

    [Fact]
    public void Only_one_extraction_can_be_in_flight()
    {
        using var gate = new ExtractionGate(Options.Create(new AnthropicOptions()), TimeProvider.System);
        Assert.True(gate.TryEnter());
        Assert.False(gate.TryEnter());
        gate.Exit();
        Assert.True(gate.TryEnter());
        gate.Exit();
    }

    [Fact]
    public void Hourly_attempt_cap_uses_a_rolling_window()
    {
        var time = new ManualTime(new DateTimeOffset(2026, 12, 9, 10, 0, 0, TimeSpan.Zero));
        using var gate = new ExtractionGate(Options.Create(new AnthropicOptions { MaxAttemptsPerHour = 2 }), time);
        Assert.True(gate.TryReserveAttempt(out _));
        time.Now = time.Now.AddMinutes(30);
        Assert.True(gate.TryReserveAttempt(out _));
        Assert.False(gate.TryReserveAttempt(out var retryAfter));
        Assert.Equal(1800, retryAfter);
        Assert.Equal(2, gate.AttemptsInLastHour);
        time.Now = time.Now.AddMinutes(30);
        Assert.Equal(1, gate.AttemptsInLastHour);
        Assert.True(gate.TryReserveAttempt(out _));
    }

    private static readonly Dictionary<string, ModelPricing> Pricing = new(StringComparer.Ordinal)
    {
        ["claude-haiku-5-5"] = new() { InputUsdPerMTok = 0.10m, OutputUsdPerMTok = 0.50m, MaxPromptTokens = 100_000, Source = "test-source", AsOf = "2026-12-08" },
    };

    [Fact]
    public void Estimate_uses_reported_tokens_and_the_answering_models_price()
    {
        var cost = CostEstimator.Estimate(new ProviderUsage(3000, 4096, 0, 0), "claude-haiku-5-5", Pricing);
        Assert.Equal("estimated", cost.Status);
        Assert.Equal(0.002348m, cost.EstimatedUsd); // 3000 × 0.10/M + 4096 × 0.50/M
        Assert.Equal("test-source", cost.PricingSource);
        Assert.Contains("not Anthropic billing", cost.Note, StringComparison.Ordinal);
    }

    [Fact]
    public void Unknown_usage_is_never_reported_as_zero()
    {
        var cost = CostEstimator.Estimate(null, "claude-haiku-5-5", Pricing);
        Assert.Equal("unknown", cost.Status);
        Assert.Null(cost.EstimatedUsd);
    }

    [Theory]
    [InlineData("claude-sonnet-5-5", 0L)] // no price configured: Haiku rates are never applied
    [InlineData(null, 0L)]
    [InlineData("claude-haiku-5-5", 10L)] // cache tokens: not covered by the configured rate card
    public void Estimate_is_unavailable_without_an_applicable_price(string? model, long cacheRead)
    {
        var cost = CostEstimator.Estimate(new ProviderUsage(1000, 100, cacheRead, 0), model, Pricing);
        Assert.Equal("unavailable", cost.Status);
        Assert.Null(cost.EstimatedUsd);
    }

    [Fact]
    public void Prompt_above_the_rate_card_limit_is_unavailable() =>
        Assert.Equal("unavailable", CostEstimator.Estimate(new ProviderUsage(100_001, 10, null, null), "claude-haiku-5-5", Pricing).Status);
}
