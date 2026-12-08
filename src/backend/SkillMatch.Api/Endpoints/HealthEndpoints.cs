using SkillMatch.Infrastructure.Health;

namespace SkillMatch.Api.Endpoints;

public static class HealthEndpoints
{
    public static RouteGroupBuilder MapHealthEndpoints(this RouteGroupBuilder api)
    {
        // Ordinary polling: cheap checks only, cached embedding verification, no paid calls.
        api.MapGet("/health", async (HealthService health, CancellationToken cancellationToken) =>
            {
                var report = await health.CheckAsync(cancellationToken);
                return report.Status == HealthStatus.Unhealthy
                    ? Results.Json(report, statusCode: StatusCodes.Status503ServiceUnavailable)
                    : Results.Ok(report);
            })
            .WithName("GetHealth")
            .Produces<HealthReport>()
            .Produces<HealthReport>(StatusCodes.Status503ServiceUnavailable);

        // Explicit refresh of the cached embedding verification (one local Ollama probe; no provider fee).
        api.MapPost("/health/embedding-verification", async (EmbeddingVerifier verifier, CancellationToken cancellationToken) =>
                Results.Ok(await verifier.VerifyAsync(cancellationToken)))
            .WithName("RefreshEmbeddingVerification")
            .Produces<EmbeddingVerification>();

        return api;
    }
}
