using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using SkillMatch.Core.Embeddings;
using SkillMatch.Infrastructure.Configuration;

namespace SkillMatch.Infrastructure.Embeddings;

/// <summary>
/// Ollama <c>/api/embed</c> provider (D18). Flow per call:
/// <list type="number">
/// <item>Verify the pinned identity with <c>/api/tags</c> (model installed, full digest equal). Otherwise nothing is generated.</item>
/// <item>Embed in batches of <see cref="EmbeddingOptions.BatchSize"/> with <c>truncate: false</c> and a per-request timeout,
/// under an overall deadline.</item>
/// <item>Provider-wide failures (unreachable, timeout, model missing, deadline) stop the call: the remaining items fail
/// with that category, with no item-by-item retry. Input-specific or ambiguous failures (HTTP 4xx/5xx with an error body,
/// count mismatch, unreadable response) are isolated by retrying that batch's items one at a time, once each.</item>
/// <item>Every vector is validated (dimensions, finite values, non-zero norm). Nothing is resized or repaired.</item>
/// <item>If any vector was generated, the identity is checked again; if it changed or cannot be verified, all generated
/// vectors are discarded.</item>
/// </list>
/// Caller cancellation propagates as <see cref="OperationCanceledException"/>.
/// </summary>
public sealed class OllamaEmbeddingProvider(
    IHttpClientFactory httpClientFactory,
    IOptions<OllamaOptions> ollamaOptions,
    IOptions<EmbeddingOptions> embeddingOptions) : IEmbeddingProvider
{
    public const string HttpClientName = "ollama-embed";

    private readonly OllamaOptions _ollama = ollamaOptions.Value;
    private readonly EmbeddingOptions _options = embeddingOptions.Value;

    public EmbeddingIdentity Identity => new(_ollama.Model, _ollama.ModelDigest, EmbeddingTemplate.Version, _ollama.Dimensions);

    public async Task<EmbeddingBatchOutcome> EmbedAsync(IReadOnlyList<EmbeddingItem> items, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(items);
        var stats = new Stats();
        if (items.Count == 0)
        {
            return new EmbeddingBatchOutcome([], 0, 0, null, null);
        }

        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(_options.RefreshDeadlineSeconds));
        using var http = httpClientFactory.CreateClient(HttpClientName);

        var identityFailure = await VerifyIdentityAsync(http, stats, cancellationToken, deadline.Token);
        if (identityFailure is not null)
        {
            return Finish(items.Select(i => Failed(i, identityFailure)).ToList(), stats, identityFailure);
        }

        var results = new Dictionary<string, EmbeddingItemResult>(StringComparer.Ordinal);
        string? providerFailure = null;
        foreach (var batch in items.Chunk(_options.BatchSize))
        {
            if (providerFailure is not null)
            {
                foreach (var item in batch)
                {
                    results[item.Key] = Failed(item, providerFailure);
                }

                continue;
            }

            var attempt = await SendAsync(http, batch, stats, cancellationToken, deadline.Token);
            if (attempt.Vectors is { } vectors)
            {
                for (var i = 0; i < batch.Length; i++)
                {
                    results[batch[i].Key] = Validate(batch[i], vectors[i], batch.Length == 1 ? attempt.PromptEvalCount : null);
                }

                continue;
            }

            if (IsProviderWide(attempt.Failure!))
            {
                providerFailure = attempt.Failure;
                foreach (var item in batch)
                {
                    results[item.Key] = Failed(item, providerFailure!);
                }

                continue;
            }

            // Input-specific or ambiguous: isolate by retrying each item once on its own.
            foreach (var item in batch)
            {
                if (providerFailure is not null)
                {
                    results[item.Key] = Failed(item, providerFailure);
                    continue;
                }

                var single = batch.Length == 1 ? attempt : await SendAsync(http, [item], stats, cancellationToken, deadline.Token);
                if (single.Vectors is { } one)
                {
                    results[item.Key] = Validate(item, one[0], single.PromptEvalCount);
                }
                else
                {
                    if (IsProviderWide(single.Failure!))
                    {
                        providerFailure = single.Failure;
                    }

                    results[item.Key] = Failed(item, single.Failure!);
                }
            }
        }

        var ordered = items.Select(i => results[i.Key]).ToList();
        if (ordered.Any(r => r.Vector is not null))
        {
            var recheck = await VerifyIdentityAsync(http, stats, cancellationToken, deadline.Token);
            if (recheck is not null)
            {
                var category = recheck == EmbeddingFailures.ModelDigestMismatch || recheck == EmbeddingFailures.ModelMissing
                    ? EmbeddingFailures.ModelIdentityChanged
                    : EmbeddingFailures.IdentityUnverifiable;
                return Finish(items.Select(i => Failed(i, category)).ToList(), stats, category);
            }
        }

        return Finish(ordered, stats, providerFailure);
    }

    public async Task<string?> VerifyIdentityAsync(CancellationToken cancellationToken)
    {
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        deadline.CancelAfter(TimeSpan.FromSeconds(_options.RefreshDeadlineSeconds));
        using var http = httpClientFactory.CreateClient(HttpClientName);
        return await VerifyIdentityAsync(http, new Stats(), cancellationToken, deadline.Token);
    }

    public static bool IsProviderWide(string failure) => failure is EmbeddingFailures.ProviderUnavailable or EmbeddingFailures.Timeout
        or EmbeddingFailures.ModelMissing or EmbeddingFailures.ModelDigestMismatch or EmbeddingFailures.IdentityUnverifiable
        or EmbeddingFailures.ModelIdentityChanged or EmbeddingFailures.DeadlineExceeded;

    private async Task<string?> VerifyIdentityAsync(HttpClient http, Stats stats, CancellationToken caller, CancellationToken deadline)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(deadline);
        timeout.CancelAfter(TimeSpan.FromSeconds(_ollama.TagsTimeoutSeconds));
        stats.IdentityRequests++;
        try
        {
            var tags = await http.GetFromJsonAsync<TagsResponse>(new Uri(_ollama.BaseUrl, "/api/tags"), timeout.Token);
            var model = tags?.Models?.FirstOrDefault(m => string.Equals(m.Name, _ollama.Model, StringComparison.Ordinal));
            return model is null ? EmbeddingFailures.ModelMissing
                : !Identity.DigestEquals(model.Digest) ? EmbeddingFailures.ModelDigestMismatch
                : null;
        }
        catch (OperationCanceledException) when (caller.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return deadline.IsCancellationRequested ? EmbeddingFailures.DeadlineExceeded : EmbeddingFailures.IdentityUnverifiable;
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or NotSupportedException)
        {
            return ex is HttpRequestException { StatusCode: null } ? EmbeddingFailures.ProviderUnavailable : EmbeddingFailures.IdentityUnverifiable;
        }
    }

    private async Task<Attempt> SendAsync(HttpClient http, EmbeddingItem[] batch, Stats stats, CancellationToken caller, CancellationToken deadline)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(deadline);
        timeout.CancelAfter(TimeSpan.FromSeconds(_options.TimeoutSeconds));
        stats.GenerationRequests++;
        try
        {
            var request = new EmbedRequest(_ollama.Model, batch.Select(b => b.Text).ToArray(), Truncate: false);
            using var response = await http.PostAsJsonAsync(new Uri(_ollama.BaseUrl, "/api/embed"), request, timeout.Token);
            if (!response.IsSuccessStatusCode)
            {
                var error = await ReadErrorAsync(response, timeout.Token);
                return new Attempt(null, null, Classify(response.StatusCode, error));
            }

            var body = await response.Content.ReadFromJsonAsync<EmbedResponse>(timeout.Token);
            if (body?.PromptEvalCount is { } count)
            {
                stats.PromptEvalCount = (stats.PromptEvalCount ?? 0) + count;
            }

            if (body?.Model is { } model && !string.Equals(model, _ollama.Model, StringComparison.Ordinal))
            {
                return new Attempt(null, null, EmbeddingFailures.ModelIdentityChanged);
            }

            return body?.Embeddings is { } vectors && vectors.Length == batch.Length
                ? new Attempt(vectors, body.PromptEvalCount, null)
                : new Attempt(null, null, body?.Embeddings is null ? EmbeddingFailures.InvalidResponse : EmbeddingFailures.CountMismatch);
        }
        catch (OperationCanceledException) when (caller.IsCancellationRequested)
        {
            throw;
        }
        catch (OperationCanceledException)
        {
            return new Attempt(null, null, deadline.IsCancellationRequested ? EmbeddingFailures.DeadlineExceeded : EmbeddingFailures.Timeout);
        }
        catch (HttpRequestException)
        {
            return new Attempt(null, null, EmbeddingFailures.ProviderUnavailable);
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException)
        {
            return new Attempt(null, null, EmbeddingFailures.InvalidResponse);
        }
    }

    /// <summary>Maps an Ollama error response to a category. Exposed for tests.</summary>
    public static string Classify(HttpStatusCode status, string? error)
    {
        var text = error ?? string.Empty;
        if (status == HttpStatusCode.NotFound && text.Contains("not found", StringComparison.OrdinalIgnoreCase))
        {
            return EmbeddingFailures.ModelMissing;
        }

        return text.Contains("context length", StringComparison.OrdinalIgnoreCase) || text.Contains("too long", StringComparison.OrdinalIgnoreCase)
            || (text.Contains("exceeds", StringComparison.OrdinalIgnoreCase) && text.Contains("length", StringComparison.OrdinalIgnoreCase))
            ? EmbeddingFailures.InputTooLong
            : EmbeddingFailures.ProviderError;
    }

    private static async Task<string?> ReadErrorAsync(HttpResponseMessage response, CancellationToken cancellationToken)
    {
        try
        {
            var body = await response.Content.ReadFromJsonAsync<ErrorResponse>(cancellationToken);
            return body?.Error;
        }
        catch (Exception ex) when (ex is JsonException or NotSupportedException or InvalidOperationException)
        {
            return null;
        }
    }

    private EmbeddingItemResult Validate(EmbeddingItem item, float[] vector, int? promptEvalCount)
    {
        var rejection = VectorValidation.Validate(vector, _ollama.Dimensions);
        return rejection == VectorRejection.None
            ? new EmbeddingItemResult(item.Key, vector, null, promptEvalCount)
            : new EmbeddingItemResult(item.Key, null, $"{EmbeddingFailures.InvalidVector}:{rejection}", null);
    }

    private static EmbeddingItemResult Failed(EmbeddingItem item, string failure) => new(item.Key, null, failure, null);

    private static EmbeddingBatchOutcome Finish(IReadOnlyList<EmbeddingItemResult> items, Stats stats, string? providerFailure) =>
        new(items, stats.GenerationRequests, stats.IdentityRequests, stats.PromptEvalCount, providerFailure);

    private sealed class Stats
    {
        public int GenerationRequests { get; set; }
        public int IdentityRequests { get; set; }
        public long? PromptEvalCount { get; set; }
    }

    private sealed record Attempt(float[][]? Vectors, int? PromptEvalCount, string? Failure);

    private sealed record EmbedRequest(
        [property: JsonPropertyName("model")] string Model,
        [property: JsonPropertyName("input")] string[] Input,
        [property: JsonPropertyName("truncate")] bool Truncate);

    private sealed record EmbedResponse(
        [property: JsonPropertyName("model")] string? Model,
        [property: JsonPropertyName("embeddings")] float[][]? Embeddings,
        [property: JsonPropertyName("prompt_eval_count")] int? PromptEvalCount);

    private sealed record ErrorResponse([property: JsonPropertyName("error")] string? Error);

    private sealed record TagsResponse([property: JsonPropertyName("models")] TagModel[]? Models);

    private sealed record TagModel(
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("digest")] string? Digest);
}
