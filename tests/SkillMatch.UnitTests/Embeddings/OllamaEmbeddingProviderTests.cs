using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Options;
using SkillMatch.Infrastructure.Configuration;
using SkillMatch.Infrastructure.Embeddings;

namespace SkillMatch.UnitTests.Embeddings;

/// <summary>Provider behavior against a TEST-ONLY scripted HTTP handler (no network, no real Ollama).</summary>
public sealed class OllamaEmbeddingProviderTests
{
    private const string DigestHex = "85462619ee721b466c5927d109d4cb765861907d5417b9109caebc4e614679f1";

    private sealed class ScriptedHandler(Func<HttpRequestMessage, string?, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        public List<(string Path, string? Body)> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var body = request.Content is null ? null : await request.Content.ReadAsStringAsync(cancellationToken);
            Requests.Add((request.RequestUri!.AbsolutePath, body));
            return await respond(request, body);
        }
    }

    private sealed class Factory(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) => new(handler, disposeHandler: false);
    }

    // Named literals let the scripted server emit "NaN" like a lenient server would; the provider must reject it.
    private static readonly JsonSerializerOptions LenientWriter = new() { NumberHandling = System.Text.Json.Serialization.JsonNumberHandling.AllowNamedFloatingPointLiterals };

    private static HttpResponseMessage Json(object body, HttpStatusCode status = HttpStatusCode.OK) =>
        new(status) { Content = new StringContent(JsonSerializer.Serialize(body, LenientWriter), Encoding.UTF8, "application/json") };

    private static HttpResponseMessage Tags(string digest = DigestHex, string name = "embeddinggemma:latest") =>
        Json(new { models = new[] { new { name, digest } } });

    private static float[] Unit(int dims = 768)
    {
        var v = new float[dims];
        v[0] = 1;
        return v;
    }

    private static string[] Inputs(string? body) =>
        JsonDocument.Parse(body!).RootElement.GetProperty("input").EnumerateArray().Select(e => e.GetString()!).ToArray();

    private static (OllamaEmbeddingProvider Provider, ScriptedHandler Handler) Create(
        Func<HttpRequestMessage, string?, Task<HttpResponseMessage>> respond, int batchSize = 2, int timeoutSeconds = 5, int deadlineSeconds = 30)
    {
        var handler = new ScriptedHandler(respond);
        var provider = new OllamaEmbeddingProvider(
            new Factory(handler),
            Options.Create(new OllamaOptions { ModelDigest = "sha256:" + DigestHex, TagsTimeoutSeconds = 2 }),
            Options.Create(new EmbeddingOptions { BatchSize = batchSize, TimeoutSeconds = timeoutSeconds, RefreshDeadlineSeconds = deadlineSeconds }));
        return (provider, handler);
    }

    private static List<EmbeddingItem> Items(params string[] texts) => texts.Select((t, i) => new EmbeddingItem("k" + i, t)).ToList();

    private static Func<HttpRequestMessage, string?, Task<HttpResponseMessage>> Ok(Func<string, float[]?>? vectorFor = null, int? promptEvalCount = 7) =>
        (req, body) =>
        {
            if (req.RequestUri!.AbsolutePath == "/api/tags")
            {
                return Task.FromResult(Tags());
            }

            var inputs = Inputs(body);
            return Task.FromResult(Json(new
            {
                model = "embeddinggemma:latest",
                embeddings = inputs.Select(t => vectorFor?.Invoke(t) ?? Unit()).ToArray(),
                prompt_eval_count = promptEvalCount,
            }));
        };

    [Fact]
    public async Task Batches_are_bounded_truncate_is_false_and_identity_is_checked_before_and_after()
    {
        var (provider, handler) = Create(Ok(), batchSize: 2);
        var outcome = await provider.EmbedAsync(Items("a", "b", "c"), CancellationToken.None);

        Assert.All(outcome.Items, i => Assert.NotNull(i.Vector));
        Assert.Equal(2, outcome.GenerationRequests); // [a, b] and [c]
        Assert.Equal(2, outcome.IdentityRequests);
        Assert.Equal(["/api/tags", "/api/embed", "/api/embed", "/api/tags"], handler.Requests.Select(r => r.Path));
        var first = JsonDocument.Parse(handler.Requests[1].Body!).RootElement;
        Assert.False(first.GetProperty("truncate").GetBoolean());
        Assert.Equal(["a", "b"], Inputs(handler.Requests[1].Body));
        Assert.Equal(14, outcome.PromptEvalCountTotal); // aggregate diagnostics
        Assert.Null(outcome.Items[0].PromptEvalCount); // batch-level count is not assigned to individual inputs
        Assert.Equal(7, outcome.Items[2].PromptEvalCount); // single-input request: the count is per input
    }

    [Theory]
    [InlineData("other-digest", EmbeddingFailures.ModelDigestMismatch)]
    [InlineData(null, EmbeddingFailures.ModelMissing)]
    public async Task Wrong_or_missing_model_generates_nothing(string? digest, string expected)
    {
        var (provider, handler) = Create((req, _) => Task.FromResult(digest is null ? Json(new { models = Array.Empty<object>() }) : Tags(digest)));
        var outcome = await provider.EmbedAsync(Items("a", "b"), CancellationToken.None);
        Assert.All(outcome.Items, i => Assert.Equal(expected, i.Failure));
        Assert.Equal(0, outcome.GenerationRequests);
        Assert.DoesNotContain(handler.Requests, r => r.Path == "/api/embed");
    }

    [Fact]
    public async Task Identity_change_after_generation_discards_every_vector()
    {
        var tagCalls = 0;
        var (provider, _) = Create((req, body) =>
            req.RequestUri!.AbsolutePath == "/api/tags" ? Task.FromResult(++tagCalls == 1 ? Tags() : Tags("changed")) : Ok()(req, body));
        var outcome = await provider.EmbedAsync(Items("a"), CancellationToken.None);
        Assert.Equal(EmbeddingFailures.ModelIdentityChanged, Assert.Single(outcome.Items).Failure);
        Assert.Null(outcome.Items[0].Vector);
    }

    [Fact]
    public async Task Input_specific_failure_is_isolated_item_by_item()
    {
        var (provider, handler) = Create((req, body) =>
        {
            if (req.RequestUri!.AbsolutePath == "/api/tags")
            {
                return Task.FromResult(Tags());
            }

            return Inputs(body).Contains("too-long")
                ? Task.FromResult(Json(new { error = "the input length exceeds the context length" }, HttpStatusCode.BadRequest))
                : Ok()(req, body);
        }, batchSize: 3);
        var outcome = await provider.EmbedAsync(Items("a", "too-long", "c"), CancellationToken.None);
        Assert.NotNull(outcome.Items[0].Vector);
        Assert.Equal(EmbeddingFailures.InputTooLong, outcome.Items[1].Failure);
        Assert.NotNull(outcome.Items[2].Vector);
        Assert.Equal(4, outcome.GenerationRequests); // 1 failed batch + 3 single retries
        Assert.Null(outcome.ProviderFailure);
    }

    [Fact]
    public async Task Provider_wide_failure_stops_without_item_retries()
    {
        var (provider, _) = Create((req, _) =>
            req.RequestUri!.AbsolutePath == "/api/tags" ? Task.FromResult(Tags()) : throw new HttpRequestException("connection refused"), batchSize: 2);
        var outcome = await provider.EmbedAsync(Items("a", "b", "c", "d"), CancellationToken.None);
        Assert.All(outcome.Items, i => Assert.Equal(EmbeddingFailures.ProviderUnavailable, i.Failure));
        Assert.Equal(1, outcome.GenerationRequests); // no retry of the batch, no further batches
        Assert.Equal(EmbeddingFailures.ProviderUnavailable, outcome.ProviderFailure);
    }

    [Fact]
    public async Task Unreachable_provider_fails_at_the_identity_check()
    {
        var (provider, _) = Create((_, _) => throw new HttpRequestException("connection refused"));
        var outcome = await provider.EmbedAsync(Items("a"), CancellationToken.None);
        Assert.Equal(EmbeddingFailures.ProviderUnavailable, outcome.ProviderFailure);
        Assert.Equal(0, outcome.GenerationRequests);
    }

    [Fact]
    public async Task Request_timeout_is_provider_wide()
    {
        var (provider, _) = Create(async (req, body) =>
        {
            if (req.RequestUri!.AbsolutePath == "/api/tags")
            {
                return Tags();
            }

            await Task.Delay(TimeSpan.FromSeconds(10), CancellationToken.None);
            return await Ok()(req, body);
        }, batchSize: 1, timeoutSeconds: 1);
        var outcome = await provider.EmbedAsync(Items("a", "b"), CancellationToken.None);
        Assert.All(outcome.Items, i => Assert.Equal(EmbeddingFailures.Timeout, i.Failure));
        Assert.Equal(1, outcome.GenerationRequests);
    }

    [Fact]
    public async Task Count_mismatch_and_invalid_vectors_are_rejected()
    {
        var (mismatch, _) = Create((req, body) => req.RequestUri!.AbsolutePath == "/api/tags"
            ? Task.FromResult(Tags())
            : Task.FromResult(Json(new { model = "embeddinggemma:latest", embeddings = new[] { Unit() } })), batchSize: 2);
        var m = await mismatch.EmbedAsync(Items("a", "b"), CancellationToken.None);
        Assert.All(m.Items, i => Assert.NotNull(i.Vector)); // isolated single retries each return one vector
        Assert.Equal(3, m.GenerationRequests);

        var nan = Unit();
        nan[5] = float.NaN;
        var (invalid, _) = Create(Ok(t => t switch { "zero" => new float[768], "nan" => nan, "short" => Unit(10), _ => null }), batchSize: 4);
        var outcome = await invalid.EmbedAsync(Items("zero", "nan", "short", "fine"), CancellationToken.None);
        Assert.Equal("InvalidVector:ZeroNorm", outcome.Items[0].Failure);
        Assert.Equal("InvalidVector:NonFinite", outcome.Items[1].Failure); // a "NaN" component is read, then rejected by vector validation
        Assert.Equal("InvalidVector:WrongDimensions", outcome.Items[2].Failure);
        Assert.NotNull(outcome.Items[3].Vector);
    }

    [Fact]
    public async Task Caller_cancellation_propagates()
    {
        using var cts = new CancellationTokenSource();
        var (provider, _) = Create(async (req, body) =>
        {
            if (req.RequestUri!.AbsolutePath == "/api/tags")
            {
                return Tags();
            }

            await cts.CancelAsync();
            await Task.Delay(TimeSpan.FromSeconds(5), cts.Token);
            return await Ok()(req, body);
        });
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => provider.EmbedAsync(Items("a"), cts.Token));
    }

    [Fact]
    public async Task Standalone_identity_check_makes_one_tags_request_and_no_embed_request()
    {
        var (ok, okHandler) = Create(Ok());
        Assert.Null(await ok.VerifyIdentityAsync(CancellationToken.None));
        Assert.Equal(["/api/tags"], okHandler.Requests.Select(r => r.Path));

        var (mismatch, _) = Create((_, _) => Task.FromResult(Tags("changed")));
        Assert.Equal(EmbeddingFailures.ModelDigestMismatch, await mismatch.VerifyIdentityAsync(CancellationToken.None));

        var (down, _) = Create((_, _) => throw new HttpRequestException("connection refused"));
        Assert.Equal(EmbeddingFailures.ProviderUnavailable, await down.VerifyIdentityAsync(CancellationToken.None));
    }

    [Theory]
    [InlineData(HttpStatusCode.BadRequest, "the input length exceeds the context length", EmbeddingFailures.InputTooLong)]
    [InlineData(HttpStatusCode.InternalServerError, "input is too long", EmbeddingFailures.InputTooLong)]
    [InlineData(HttpStatusCode.NotFound, "model \"x\" not found, try pulling it first", EmbeddingFailures.ModelMissing)]
    [InlineData(HttpStatusCode.InternalServerError, "something else", EmbeddingFailures.ProviderError)]
    public void Error_classification(HttpStatusCode status, string error, string expected) =>
        Assert.Equal(expected, OllamaEmbeddingProvider.Classify(status, error));
}
