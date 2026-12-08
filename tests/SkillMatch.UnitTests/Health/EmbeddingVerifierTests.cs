using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SkillMatch.Infrastructure.Configuration;
using SkillMatch.Infrastructure.Health;
using SkillMatch.UnitTests.Fakes;

namespace SkillMatch.UnitTests.Health;

public sealed class EmbeddingVerifierTests
{
    private static EmbeddingVerifier Create(FakeOllamaClient fake) =>
        new(fake, Options.Create(new OllamaOptions { ModelDigest = TestValues.Digest }), TimeProvider.System, NullLogger<EmbeddingVerifier>.Instance);

    [Fact]
    public void Current_is_pending_before_any_probe_and_makes_no_call()
    {
        var fake = new FakeOllamaClient();
        using var verifier = Create(fake);

        var current = verifier.Current;

        Assert.Equal(EmbeddingVerificationStatus.Pending, current.Status);
        Assert.Null(current.VerifiedAt);
        Assert.Equal(0, fake.EmbedCalls);
    }

    [Fact]
    public async Task Successful_probe_is_cached_with_timestamp_and_dimensions()
    {
        var fake = new FakeOllamaClient();
        using var verifier = Create(fake);

        var result = await verifier.VerifyAsync(TestContext.Current.CancellationToken);

        Assert.Equal(EmbeddingVerificationStatus.Ok, result.Status);
        Assert.Equal(768, result.Dimensions);
        Assert.NotNull(result.VerifiedAt);
        Assert.Same(result, verifier.Current);
        _ = verifier.Current;
        Assert.Equal(1, fake.EmbedCalls);
    }

    [Fact]
    public async Task Wrong_dimension_probe_fails_verification()
    {
        var fake = new FakeOllamaClient { Embedding = () => TestValues.UnitVector(512) };
        using var verifier = Create(fake);

        var result = await verifier.VerifyAsync(TestContext.Current.CancellationToken);

        Assert.Equal(EmbeddingVerificationStatus.Failed, result.Status);
        Assert.Equal(512, result.Dimensions);
        Assert.Equal("InvalidVector:WrongDimensions", result.ErrorCategory);
    }

    [Fact]
    public async Task Non_finite_probe_fails_verification()
    {
        var fake = new FakeOllamaClient
        {
            Embedding = () =>
            {
                var v = TestValues.UnitVector(768);
                v[5] = float.NaN;
                return v;
            },
        };
        using var verifier = Create(fake);

        var result = await verifier.VerifyAsync(TestContext.Current.CancellationToken);

        Assert.Equal("InvalidVector:NonFinite", result.ErrorCategory);
    }

    [Fact]
    public async Task Provider_error_is_reported_as_failed_not_thrown()
    {
        var fake = new FakeOllamaClient { Embedding = () => throw new HttpRequestException("connection refused") };
        using var verifier = Create(fake);

        var result = await verifier.VerifyAsync(TestContext.Current.CancellationToken);

        Assert.Equal(EmbeddingVerificationStatus.Failed, result.Status);
        Assert.Equal(nameof(HttpRequestException), result.ErrorCategory);
        Assert.Null(result.Dimensions);
    }
}
