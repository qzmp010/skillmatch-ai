using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SkillMatch.Infrastructure.Configuration;
using SkillMatch.Infrastructure.Embeddings;

namespace SkillMatch.Infrastructure.Matching;

public static class MatchingServiceCollectionExtensions
{
    /// <summary>Registers the held-out guard, the embedding provider/service and the matching service.</summary>
    public static IServiceCollection AddSkillMatchMatching(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<MatchingOptions>().Bind(configuration.GetSection(MatchingOptions.SectionName));
        services.AddSingleton<HeldOutProjectGuard>();
        services.AddSkillMatchEmbeddings(configuration);
        services.AddScoped<MatchingService>();
        return services;
    }

    /// <summary>Embedding provider (Ollama), refresh gate and embedding service. Also used by the CLI.</summary>
    public static IServiceCollection AddSkillMatchEmbeddings(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<OllamaOptions>()
            .Bind(configuration.GetSection(OllamaOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddOptions<EmbeddingOptions>()
            .Bind(configuration.GetSection(EmbeddingOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.TryAddSingleton(TimeProvider.System);
        services.AddHttpClient(OllamaEmbeddingProvider.HttpClientName);
        services.TryAddSingleton<IEmbeddingProvider, OllamaEmbeddingProvider>();
        services.TryAddSingleton<EmbeddingRefreshGate>();
        services.TryAddScoped<EmbeddingService>();
        return services;
    }
}
