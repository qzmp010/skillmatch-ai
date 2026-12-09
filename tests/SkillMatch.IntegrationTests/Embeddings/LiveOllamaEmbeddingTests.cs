using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;
using SkillMatch.Core.Embeddings;
using SkillMatch.Infrastructure.Configuration;
using SkillMatch.Infrastructure.Embeddings;
using SkillMatch.IntegrationTests.Health;

namespace SkillMatch.IntegrationTests.Embeddings;

/// <summary>
/// Real local Ollama (127.0.0.1:11434, pinned embeddinggemma digest; no provider fee). Fixed synthetic texts only.
/// Excluded with <c>--filter-not-trait "live=ollama"</c>.
/// </summary>
public sealed class LiveOllamaEmbeddingTests
{
    private static OllamaEmbeddingProvider Provider(int batchSize = 16)
    {
        var services = new ServiceCollection();
        services.AddHttpClient(OllamaEmbeddingProvider.HttpClientName);
        var sp = services.BuildServiceProvider();
        return new OllamaEmbeddingProvider(
            sp.GetRequiredService<IHttpClientFactory>(),
            Options.Create(new OllamaOptions { ModelDigest = "sha256:" + CountingFakeOllamaClient.DigestHex }),
            Options.Create(new EmbeddingOptions { BatchSize = batchSize }));
    }

    [Fact]
    [Trait("live", "ollama")]
    public async Task Real_batch_returns_valid_768_dimension_vectors_for_both_roles()
    {
        var provider = Provider();
        var query = CanonicalText.ForProject(new ProjectEmbeddingSource("Synthetic fixture: build a REST API for a fictional ledger.", ["Java"], ["Apache Kafka"]));
        var doc = CanonicalText.ForEmployee(new EmployeeEmbeddingSource("Engineer", "Fictional backend profile.", "Built fictional services.", ["Java"]));
        var outcome = await provider.EmbedAsync([new EmbeddingItem("q", query.Text), new EmbeddingItem("d", doc.Text)], TestContext.Current.CancellationToken);

        Assert.Null(outcome.ProviderFailure);
        Assert.All(outcome.Items, i =>
        {
            Assert.Null(i.Failure);
            Assert.Equal(768, i.Vector!.Length);
            Assert.Equal(VectorRejection.None, VectorValidation.Validate(i.Vector, 768));
        });
        Assert.Equal(1, outcome.GenerationRequests);
        Assert.Equal(2, outcome.IdentityRequests); // pinned digest verified before and after
        Assert.True(outcome.PromptEvalCountTotal > 0);
        Assert.Null(await provider.VerifyIdentityAsync(TestContext.Current.CancellationToken)); // warm-path identity check against the real install
        TestContext.Current.SendDiagnosticMessage($"live batch: prompt_eval_count total {outcome.PromptEvalCountTotal}");
    }

    [Fact]
    [Trait("live", "ollama")]
    public async Task Input_over_the_context_window_fails_instead_of_being_truncated()
    {
        // About 3,000 distinct synthetic words: far beyond the 2K-token context. With truncate:false Ollama must refuse.
        var longText = EmbeddingTemplate.DocumentPrefix + string.Join(' ', Enumerable.Range(0, 3000).Select(i => $"word{i}"));
        var outcome = await Provider().EmbedAsync([new EmbeddingItem("long", longText)], TestContext.Current.CancellationToken);

        var item = Assert.Single(outcome.Items);
        Assert.Null(item.Vector);
        Assert.Equal(EmbeddingFailures.InputTooLong, item.Failure);
        TestContext.Current.SendDiagnosticMessage($"overflow: {longText.Length} chars → {item.Failure}");
    }
}
