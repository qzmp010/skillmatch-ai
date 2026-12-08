using Microsoft.Extensions.Options;
using SkillMatch.Infrastructure.Configuration;
using SkillMatch.Infrastructure.Ollama;
using SkillMatch.Infrastructure.Persistence;

namespace SkillMatch.Infrastructure.Health;

/// <summary>
/// Aggregates health: database (cheap queries), Ollama reachability and digest (<c>/api/tags</c> only),
/// the cached embedding verification and whether Claude is configured. Makes no embedding or paid calls.
/// </summary>
public sealed class HealthService(
    IDatabaseHealthProbe database,
    IOllamaClient ollama,
    EmbeddingVerifier verifier,
    IOptions<OllamaOptions> ollamaOptions,
    IOptions<AnthropicOptions> anthropicOptions,
    TimeProvider timeProvider)
{
    public async Task<HealthReport> CheckAsync(CancellationToken cancellationToken)
    {
        var db = await database.CheckAsync(cancellationToken);
        var ollamaHealth = await CheckOllamaAsync(cancellationToken);
        var verification = verifier.Current;
        var anthropic = anthropicOptions.Value;
        var claude = new ClaudeHealth(anthropic.IsConfigured, string.IsNullOrWhiteSpace(anthropic.Model) ? null : anthropic.Model);

        return new HealthReport(Aggregate(db, ollamaHealth, verification), timeProvider.GetUtcNow(), db, ollamaHealth, verification, claude);
    }

    /// <summary>
    /// Unhealthy only when the database is unreachable. Ollama, digest, extension, migration or
    /// verification problems are "degraded" (structured matching can still work). Claude not being
    /// configured is informational and does not change the status.
    /// </summary>
    public static string Aggregate(DatabaseHealth db, OllamaHealth ollama, EmbeddingVerification verification)
    {
        if (!db.Reachable)
        {
            return HealthStatus.Unhealthy;
        }

        var allGood = db.VectorExtensionInstalled
            && db.PendingMigrations == 0
            && ollama.Reachable
            && ollama.ModelInstalled
            && ollama.DigestMatches
            && verification.Status == EmbeddingVerificationStatus.Ok;
        return allGood ? HealthStatus.Ok : HealthStatus.Degraded;
    }

    public static string NormalizeDigest(string? digest)
    {
        var value = (digest ?? string.Empty).Trim().ToLowerInvariant();
        return value.StartsWith("sha256:", StringComparison.Ordinal) ? value["sha256:".Length..] : value;
    }

    private async Task<OllamaHealth> CheckOllamaAsync(CancellationToken cancellationToken)
    {
        var options = ollamaOptions.Value;
        try
        {
            var models = await ollama.ListModelsAsync(cancellationToken);
            var model = models.FirstOrDefault(m => string.Equals(m.Name, options.Model, StringComparison.Ordinal));
            var actual = model is null ? null : "sha256:" + NormalizeDigest(model.Digest);
            var matches = model is not null
                && NormalizeDigest(options.ModelDigest).Length > 0
                && NormalizeDigest(model.Digest) == NormalizeDigest(options.ModelDigest);
            return new OllamaHealth(true, options.Model, model is not null, options.ModelDigest, actual, matches,
                model is null ? "ModelNotInstalled" : matches ? null : "DigestMismatch");
        }
        catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
        {
            throw;
        }
        catch (Exception ex) when (ex is HttpRequestException or TaskCanceledException or InvalidOperationException or System.Text.Json.JsonException)
        {
            return new OllamaHealth(false, options.Model, false, options.ModelDigest, null, false,
                ex is TaskCanceledException ? "Timeout" : ex.GetType().Name);
        }
    }
}
