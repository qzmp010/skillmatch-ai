using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace SkillMatch.Infrastructure.Matching;

public static class MatchingServiceCollectionExtensions
{
    /// <summary>Registers the held-out guard (singleton, loaded once) and the matching service.</summary>
    public static IServiceCollection AddSkillMatchMatching(this IServiceCollection services, IConfiguration configuration)
    {
        services.AddOptions<MatchingOptions>().Bind(configuration.GetSection(MatchingOptions.SectionName));
        services.AddSingleton<HeldOutProjectGuard>();
        services.AddScoped<MatchingService>();
        return services;
    }
}
