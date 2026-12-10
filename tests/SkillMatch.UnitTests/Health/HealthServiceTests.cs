using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SkillMatch.Infrastructure.Configuration;
using SkillMatch.Infrastructure.Health;
using SkillMatch.Infrastructure.Ollama;
using SkillMatch.UnitTests.Fakes;

namespace SkillMatch.UnitTests.Health;

public sealed class HealthServiceTests : IDisposable
{
    private static readonly DatabaseHealth HealthyDb = new(true, "0.8.7", 0, null);
    private readonly FakeOllamaClient _ollama = new();
    private readonly OllamaOptions _ollamaOptions = new() { ModelDigest = TestValues.Digest };
    private readonly EmbeddingVerifier _verifier;

    public HealthServiceTests()
    {
        _verifier = new EmbeddingVerifier(_ollama, Options.Create(_ollamaOptions), TimeProvider.System, NullLogger<EmbeddingVerifier>.Instance);
    }

    public void Dispose() => _verifier.Dispose();

    private HealthService Create(DatabaseHealth? db = null, AnthropicOptions? anthropic = null) =>
        new(new FakeDatabaseHealthProbe(db ?? HealthyDb), _ollama, _verifier,
            Options.Create(_ollamaOptions), Options.Create(anthropic ?? new AnthropicOptions()), TimeProvider.System);

    [Fact]
    public async Task Repeated_health_polls_never_request_an_embedding()
    {
        var ct = TestContext.Current.CancellationToken;
        await _verifier.VerifyAsync(ct);
        var service = Create();

        for (var i = 0; i < 5; i++)
        {
            await service.CheckAsync(ct);
        }

        Assert.Equal(1, _ollama.EmbedCalls); // only the explicit verification above
        Assert.Equal(5, _ollama.ListModelsCalls);
    }

    [Fact]
    public async Task All_checks_passing_reports_ok()
    {
        var ct = TestContext.Current.CancellationToken;
        await _verifier.VerifyAsync(ct);

        var report = await Create().CheckAsync(ct);

        Assert.Equal(HealthStatus.Ok, report.Status);
        Assert.True(report.Ollama.DigestMatches);
        Assert.Equal(TestValues.Digest, report.Ollama.ActualDigest);
        Assert.Equal(EmbeddingVerificationStatus.Ok, report.EmbeddingVerification.Status);
    }

    [Fact]
    public async Task Pending_verification_is_degraded()
    {
        var report = await Create().CheckAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HealthStatus.Degraded, report.Status);
        Assert.Equal(EmbeddingVerificationStatus.Pending, report.EmbeddingVerification.Status);
        Assert.Equal(0, _ollama.EmbedCalls);
    }

    [Fact]
    public async Task Digest_mismatch_is_degraded()
    {
        var ct = TestContext.Current.CancellationToken;
        await _verifier.VerifyAsync(ct);
        _ollama.Models = () => [new OllamaModelInfo("embeddinggemma:latest", new string('a', 64), 768)];

        var report = await Create().CheckAsync(ct);

        Assert.Equal(HealthStatus.Degraded, report.Status);
        Assert.False(report.Ollama.DigestMatches);
        Assert.Equal("DigestMismatch", report.Ollama.ErrorCategory);
    }

    [Fact]
    public async Task Missing_model_is_degraded()
    {
        _ollama.Models = () => [new OllamaModelInfo("other:latest", TestValues.DigestHex, 768)];

        var report = await Create().CheckAsync(TestContext.Current.CancellationToken);

        Assert.False(report.Ollama.ModelInstalled);
        Assert.Equal("ModelNotInstalled", report.Ollama.ErrorCategory);
    }

    [Fact]
    public async Task Unreachable_ollama_is_degraded_not_unhealthy()
    {
        _ollama.Models = () => throw new HttpRequestException("refused");

        var report = await Create().CheckAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HealthStatus.Degraded, report.Status);
        Assert.False(report.Ollama.Reachable);
    }

    [Fact]
    public async Task Unreachable_database_is_unhealthy()
    {
        var report = await Create(new DatabaseHealth(false, null, null, "NpgsqlException")).CheckAsync(TestContext.Current.CancellationToken);

        Assert.Equal(HealthStatus.Unhealthy, report.Status);
    }

    [Fact]
    public async Task Missing_vector_extension_or_pending_migrations_is_degraded()
    {
        var ct = TestContext.Current.CancellationToken;
        await _verifier.VerifyAsync(ct);

        Assert.Equal(HealthStatus.Degraded, (await Create(new DatabaseHealth(true, null, 0, null)).CheckAsync(ct)).Status);
        Assert.Equal(HealthStatus.Degraded, (await Create(new DatabaseHealth(true, "0.8.7", 1, null)).CheckAsync(ct)).Status);
    }

    [Theory]
    [InlineData(null, "claude-haiku-5-5", false)]
    [InlineData("", "claude-haiku-5-5", false)]
    [InlineData("   ", "claude-haiku-5-5", false)]
    [InlineData("test-placeholder-not-a-real-key", "claude-haiku-5-5", true)]
    [InlineData("test-placeholder-not-a-real-key", "", false)] // SM-05: a model ID is also required
    public async Task Claude_configured_reflects_key_and_model_presence_without_exposing_the_key(string? key, string model, bool expected)
    {
        var ct = TestContext.Current.CancellationToken;
        await _verifier.VerifyAsync(ct);
        var anthropic = new AnthropicOptions { ApiKey = key, Model = model };

        var report = await Create(anthropic: anthropic).CheckAsync(ct);

        Assert.Equal(expected, report.Claude.Configured);
        Assert.Equal(HealthStatus.Ok, report.Status); // Claude status is informational only
        if (key is not null)
        {
            Assert.DoesNotContain(key.Trim().Length > 0 ? key : "\u0000", anthropic.ToString(), StringComparison.Ordinal);
        }
    }

    [Theory]
    [InlineData("sha256:ABC", "abc")]
    [InlineData("abc", "abc")]
    [InlineData(" sha256:abc ", "abc")]
    [InlineData(null, "")]
    public void NormalizeDigest_strips_prefix_and_case(string? input, string expected) =>
        Assert.Equal(expected, HealthService.NormalizeDigest(input));
}
