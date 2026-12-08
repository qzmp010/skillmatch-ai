using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SkillMatch.Infrastructure.Configuration;
using SkillMatch.Infrastructure.Ollama;

namespace SkillMatch.Infrastructure.Health;

public static class HealthServiceCollectionExtensions
{
    public static IServiceCollection AddSkillMatchHealth(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<OllamaOptions>()
            .Bind(configuration.GetSection(OllamaOptions.SectionName))
            .ValidateDataAnnotations()
            .ValidateOnStart();
        services.AddOptions<AnthropicOptions>().Bind(configuration.GetSection(AnthropicOptions.SectionName));

        services.TryAddSingleton(TimeProvider.System);
        services.AddHttpClient(OllamaClient.HttpClientName);
        services.AddSingleton<IOllamaClient, OllamaClient>();
        services.AddSingleton<EmbeddingVerifier>();
        services.AddHostedService<EmbeddingVerificationStartupService>();
        services.AddScoped<HealthService>();
        return services;
    }
}
