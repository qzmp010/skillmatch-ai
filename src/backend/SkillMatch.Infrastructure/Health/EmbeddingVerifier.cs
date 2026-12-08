using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SkillMatch.Core.Embeddings;
using SkillMatch.Infrastructure.Configuration;
using SkillMatch.Infrastructure.Ollama;

namespace SkillMatch.Infrastructure.Health;

/// <summary>
/// Runs one embedding probe on demand (startup or explicit refresh) and caches the result.
/// Health polling only reads <see cref="Current"/>; it never triggers an embedding request.
/// </summary>
public sealed partial class EmbeddingVerifier(
    IOllamaClient ollama,
    IOptions<OllamaOptions> options,
    TimeProvider timeProvider,
    ILogger<EmbeddingVerifier> logger) : IDisposable
{
    /// <summary>Fixed synthetic probe text; contains no user or personal data.</summary>
    public const string ProbeText = "Synthetic health probe: REST API development with PostgreSQL.";

    private readonly OllamaOptions _options = options.Value;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private EmbeddingVerification? _current;

    public EmbeddingVerification Current => Volatile.Read(ref _current)
        ?? new EmbeddingVerification(EmbeddingVerificationStatus.Pending, _options.Model, _options.Dimensions, null, null, null);

    public async Task<EmbeddingVerification> VerifyAsync(CancellationToken cancellationToken)
    {
        await _gate.WaitAsync(cancellationToken);
        try
        {
            var result = await ProbeAsync(cancellationToken);
            Volatile.Write(ref _current, result);
            LogVerification(logger, result.Status, result.Model, result.Dimensions, result.ErrorCategory);
            return result;
        }
        finally
        {
            _gate.Release();
        }
    }

    private async Task<EmbeddingVerification> ProbeAsync(CancellationToken cancellationToken)
    {
        float[] vector;
        try
        {
            vector = await ollama.EmbedOneAsync(ProbeText, cancellationToken);
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or System.Text.Json.JsonException)
        {
            return Failed(null, ex is TaskCanceledException ? "Timeout" : ex.GetType().Name);
        }

        var rejection = VectorValidation.Validate(vector, _options.Dimensions);
        return rejection == VectorRejection.None
            ? new EmbeddingVerification(EmbeddingVerificationStatus.Ok, _options.Model, _options.Dimensions, vector.Length, timeProvider.GetUtcNow(), null)
            : Failed(vector.Length, $"InvalidVector:{rejection}");
    }

    private EmbeddingVerification Failed(int? dimensions, string category) =>
        new(EmbeddingVerificationStatus.Failed, _options.Model, _options.Dimensions, dimensions, timeProvider.GetUtcNow(), category);

    public void Dispose() => _gate.Dispose();

    [LoggerMessage(Level = LogLevel.Information,
        Message = "Embedding verification {Status}: model {Model}, dimensions {Dimensions}, error {ErrorCategory}")]
    private static partial void LogVerification(ILogger logger, string status, string model, int? dimensions, string? errorCategory);
}
