using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SkillMatch.Infrastructure.Configuration;

namespace SkillMatch.Infrastructure.Extraction;

public static class ExtractionServiceCollectionExtensions
{
    /// <summary>
    /// Registers Claude skill extraction. The authenticated client never follows redirects, keeps no cookies, redacts every
    /// header in HttpClient logs and bounds the response buffer. Options are validated at startup; a missing key is valid
    /// (extraction then reports itself unavailable). Requires <c>AddSkillMatchHealth</c> (binds <see cref="AnthropicOptions"/>)
    /// and <c>AddSkillMatchMatching</c> (held-out guard).
    /// </summary>
    public static IServiceCollection AddSkillMatchExtraction(this IServiceCollection services)
    {
        services.AddOptions<AnthropicOptions>().ValidateDataAnnotations().ValidateOnStart();
        services.TryAddSingleton(TimeProvider.System);
        services.AddHttpClient(AnthropicGenerativeAiProvider.HttpClientName, client =>
            {
                client.MaxResponseContentBufferSize = AnthropicGenerativeAiProvider.MaxResponseBytes;
            })
            .ConfigurePrimaryHttpMessageHandler(() => new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false })
            .RedactLoggedHeaders(_ => true);
        services.TryAddSingleton<IGenerativeAiProvider, AnthropicGenerativeAiProvider>();
        services.TryAddSingleton<ExtractionGate>();
        services.TryAddScoped<SkillExtractionService>();
        return services;
    }
}
