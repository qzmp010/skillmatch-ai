using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SkillMatch.Infrastructure.Persistence;
using SkillMatch.IntegrationTests.Infrastructure;

namespace SkillMatch.IntegrationTests.Health;

[Collection(TestDatabaseDefinition.Name)]
public sealed class HealthEndpointTests(TestDatabase database)
{
    [Fact]
    public async Task Health_reports_real_database_and_cached_verification_without_embed_calls_on_polls()
    {
        var ct = TestContext.Current.CancellationToken;
        var fake = new CountingFakeOllamaClient();
        await using var factory = new HealthApiFactory(database.ConnectionString, fake);
        using var client = factory.CreateClient();

        // The app really is pointed at skillmatch_test.
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<SkillMatchDbContext>();
            TestDatabaseGuard.Verify(db.Database.GetConnectionString());
        }

        var startup = await factory.WaitForStartupVerificationAsync(ct);
        Assert.Equal("ok", startup.Status);
        var embedCallsAfterStartup = fake.EmbedCalls;
        Assert.Equal(1, embedCallsAfterStartup);

        JsonElement body = default;
        for (var i = 0; i < 5; i++)
        {
            using var response = await client.GetAsync(new Uri("/api/health", UriKind.Relative), ct);
            Assert.Equal(HttpStatusCode.OK, response.StatusCode);
            body = await response.Content.ReadFromJsonAsync<JsonElement>(ct);
        }

        Assert.Equal(embedCallsAfterStartup, fake.EmbedCalls); // polling never embeds
        Assert.Equal(5, fake.ListModelsCalls);

        Assert.Equal("ok", body.GetProperty("status").GetString());
        var dbJson = body.GetProperty("database");
        Assert.True(dbJson.GetProperty("reachable").GetBoolean());
        Assert.True(dbJson.GetProperty("vectorExtensionInstalled").GetBoolean());
        Assert.Equal(0, dbJson.GetProperty("pendingMigrations").GetInt32());
        Assert.True(body.GetProperty("ollama").GetProperty("digestMatches").GetBoolean());
        var verification = body.GetProperty("embeddingVerification");
        Assert.Equal(768, verification.GetProperty("dimensions").GetInt32());
        Assert.Equal(startup.VerifiedAt, verification.GetProperty("verifiedAt").GetDateTimeOffset());
        Assert.False(body.GetProperty("claude").GetProperty("configured").GetBoolean());

        // Explicit refresh runs exactly one more probe.
        using var refresh = await client.PostAsync(new Uri("/api/health/embedding-verification", UriKind.Relative), null, ct);
        Assert.Equal(HttpStatusCode.OK, refresh.StatusCode);
        Assert.Equal(embedCallsAfterStartup + 1, fake.EmbedCalls);
    }

    [Fact]
    [Trait("live", "ollama")]
    public async Task Live_local_ollama_verification_reports_768_dimensions_and_pinned_digest()
    {
        // Uses the real local Ollama on 127.0.0.1:11434 (no provider fee). Excluded with --filter-not-trait "live=ollama".
        var ct = TestContext.Current.CancellationToken;
        await using var factory = new HealthApiFactory(database.ConnectionString, ollama: null);
        using var client = factory.CreateClient();

        var startup = await factory.WaitForStartupVerificationAsync(ct);
        Assert.Equal("ok", startup.Status);
        Assert.Equal(768, startup.Dimensions);

        var body = await client.GetFromJsonAsync<JsonElement>(new Uri("/api/health", UriKind.Relative), ct);
        var ollama = body.GetProperty("ollama");
        Assert.True(ollama.GetProperty("reachable").GetBoolean());
        Assert.True(ollama.GetProperty("digestMatches").GetBoolean());
        Assert.Equal("ok", body.GetProperty("status").GetString());
    }
}
