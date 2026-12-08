using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SkillMatch.Infrastructure.Health;
using SkillMatch.Infrastructure.Ollama;
using SkillMatch.IntegrationTests.Infrastructure;

namespace SkillMatch.IntegrationTests.Health;

/// <summary>
/// Hosts the real API in-memory against the guarded <c>skillmatch_test</c> database.
/// Environment "IntegrationTest" means user-secrets (and the dev connection string) are not loaded.
/// When <paramref name="ollama"/> is provided it replaces the real client (TEST-ONLY fake).
/// </summary>
public sealed class HealthApiFactory(string testConnectionString, IOllamaClient? ollama) : WebApplicationFactory<Program>
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        TestDatabaseGuard.Verify(testConnectionString);
        builder.UseEnvironment("IntegrationTest");
        builder.UseSetting("ConnectionStrings:SkillMatch", testConnectionString);
        builder.UseSetting("Anthropic:ApiKey", string.Empty);
        builder.ConfigureServices(services =>
        {
            if (ollama is not null)
            {
                services.RemoveAll<IOllamaClient>();
                services.AddSingleton(ollama);
            }
        });
    }

    public async Task<EmbeddingVerification> WaitForStartupVerificationAsync(CancellationToken cancellationToken)
    {
        var verifier = Services.GetRequiredService<EmbeddingVerifier>();
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(60));
        while (verifier.Current.Status == EmbeddingVerificationStatus.Pending)
        {
            await Task.Delay(50, timeout.Token);
        }

        return verifier.Current;
    }
}

/// <summary>TEST-ONLY fake Ollama client with call counters; returns a canned unit vector.</summary>
public sealed class CountingFakeOllamaClient : IOllamaClient
{
    public const string DigestHex = "85462619ee721b466c5927d109d4cb765861907d5417b9109caebc4e614679f1";

    private int _embedCalls;
    private int _listCalls;

    public int EmbedCalls => Volatile.Read(ref _embedCalls);
    public int ListModelsCalls => Volatile.Read(ref _listCalls);

    public Task<IReadOnlyList<OllamaModelInfo>> ListModelsAsync(CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _listCalls);
        return Task.FromResult<IReadOnlyList<OllamaModelInfo>>([new OllamaModelInfo("embeddinggemma:latest", DigestHex, 768)]);
    }

    public Task<float[]> EmbedOneAsync(string input, CancellationToken cancellationToken)
    {
        Interlocked.Increment(ref _embedCalls);
        var v = new float[768];
        v[0] = 1f;
        return Task.FromResult(v);
    }
}
