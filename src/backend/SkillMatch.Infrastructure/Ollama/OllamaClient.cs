using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Options;
using SkillMatch.Infrastructure.Configuration;

namespace SkillMatch.Infrastructure.Ollama;

public sealed class OllamaClient(IHttpClientFactory httpClientFactory, IOptions<OllamaOptions> options) : IOllamaClient
{
    public const string HttpClientName = "ollama";

    private readonly OllamaOptions _options = options.Value;

    public async Task<IReadOnlyList<OllamaModelInfo>> ListModelsAsync(CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(_options.TagsTimeoutSeconds));

        using var httpClient = httpClientFactory.CreateClient(HttpClientName);
        var response = await httpClient.GetFromJsonAsync<TagsResponse>(new Uri(_options.BaseUrl, "/api/tags"), timeout.Token)
            ?? throw new InvalidOperationException("Empty /api/tags response.");
        return (response.Models ?? [])
            .Select(m => new OllamaModelInfo(m.Name ?? string.Empty, m.Digest ?? string.Empty, m.Details?.EmbeddingLength))
            .ToList();
    }

    public async Task<float[]> EmbedOneAsync(string input, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(_options.TimeoutSeconds));

        using var httpClient = httpClientFactory.CreateClient(HttpClientName);
        var request = new EmbedRequest(_options.Model, [input], Truncate: false);
        using var response = await httpClient.PostAsJsonAsync(new Uri(_options.BaseUrl, "/api/embed"), request, timeout.Token);
        response.EnsureSuccessStatusCode();
        var body = await response.Content.ReadFromJsonAsync<EmbedResponse>(timeout.Token)
            ?? throw new InvalidOperationException("Empty /api/embed response.");
        if (body.Embeddings is not { Length: 1 })
        {
            throw new InvalidOperationException("Unexpected embedding count in /api/embed response.");
        }

        return body.Embeddings[0];
    }

    private sealed record EmbedRequest(
        [property: JsonPropertyName("model")] string Model,
        [property: JsonPropertyName("input")] string[] Input,
        [property: JsonPropertyName("truncate")] bool Truncate);

    private sealed record EmbedResponse([property: JsonPropertyName("embeddings")] float[][]? Embeddings);

    private sealed record TagsResponse([property: JsonPropertyName("models")] TagModel[]? Models);

    private sealed record TagModel(
        [property: JsonPropertyName("name")] string? Name,
        [property: JsonPropertyName("digest")] string? Digest,
        [property: JsonPropertyName("details")] TagDetails? Details);

    private sealed record TagDetails([property: JsonPropertyName("embedding_length")] int? EmbeddingLength);
}
