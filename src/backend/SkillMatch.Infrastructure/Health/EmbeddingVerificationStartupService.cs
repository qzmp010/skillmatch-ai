using Microsoft.Extensions.Hosting;

namespace SkillMatch.Infrastructure.Health;

/// <summary>Runs the single embedding verification probe once after startup, without blocking it.</summary>
public sealed class EmbeddingVerificationStartupService(EmbeddingVerifier verifier) : BackgroundService
{
    protected override Task ExecuteAsync(CancellationToken stoppingToken) => verifier.VerifyAsync(stoppingToken);
}
