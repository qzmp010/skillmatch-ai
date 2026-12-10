using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SkillMatch.Infrastructure.Health;
using SkillMatch.Infrastructure.Matching;
using SkillMatch.Infrastructure.Ollama;

namespace SkillMatch.Infrastructure.Evaluation;

public static class EvaluationServiceCollectionExtensions
{
    /// <summary>
    /// Registers the SM-06 evaluation runner and its dependencies (matching, embeddings, Ollama identity). Used only by the
    /// CLI composition (<c>skillmatch evaluate</c>); the API never calls this, so the runner and the freeze-gated path are
    /// not resolvable there (D86). Persistence must already target the guarded evaluation database.
    /// </summary>
    public static IServiceCollection AddSkillMatchEvaluation(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddSkillMatchMatching(configuration);
        services.AddHttpClient(OllamaClient.HttpClientName);
        services.TryAddSingleton<IOllamaClient, OllamaClient>();
        services.TryAddSingleton<EmbeddingVerifier>();
        services.AddScoped<EvaluationRunner>();
        return services;
    }
}
