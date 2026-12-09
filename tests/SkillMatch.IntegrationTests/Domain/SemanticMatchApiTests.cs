using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SkillMatch.Core.Embeddings;
using SkillMatch.Infrastructure.Embeddings;
using SkillMatch.Infrastructure.Matching;
using SkillMatch.IntegrationTests.Health;
using SkillMatch.IntegrationTests.Infrastructure;
using static SkillMatch.IntegrationTests.Infrastructure.DomainTestSupport;

namespace SkillMatch.IntegrationTests.Domain;

/// <summary>
/// SM-04 semantic, hybrid and compare matching against real PostgreSQL/pgvector (<c>skillmatch_test</c>) with a
/// TEST-ONLY embedding provider that returns known directions, so cosine values are hand-calculable:
/// query = (1, 0); "marker-alpha" = (3, 4) → c = 0.6, S = 0.8; "marker-beta" = (0, 1) → c = 0, S = 0.5;
/// "marker-gamma" = (−1, 0) → c = −1, S = 0. Independent fixtures only.
/// </summary>
[Collection(TestDatabaseDefinition.Name)]
public sealed class SemanticMatchApiTests(TestDatabase database)
{
    private static object Employee(string name, Guid[] skills, decimal? totalYears, string summary, string availability = "Available") => new
    {
        displayName = name,
        title = "Engineer",
        department = (string?)null,
        summary,
        experienceText = "Fictional experience.",
        totalYears,
        availability,
        skills = skills.Select(id => new { skillId = id, proficiency = (int?)null, years = (decimal?)null, evidence = (string?)null, source = "manual" }).ToArray(),
        certifications = Array.Empty<object>(),
    };

    private static object Project(Guid[] required, Guid[] preferred, string description = "Fixture ledger project.", decimal? minimumYears = null) => new
    {
        name = "Fixture Project",
        description,
        minimumYears,
        availabilityRequired = false,
        status = "Active",
        startDate = (string?)null,
        endDate = (string?)null,
        skills = required.Select(id => new { skillId = id, kind = "Required", notes = (string?)null })
            .Concat(preferred.Select(id => new { skillId = id, kind = "Preferred", notes = (string?)null })).ToArray(),
    };

    private static float[]? Vectors(string text) =>
        text.StartsWith(EmbeddingTemplate.QueryPrefix, StringComparison.Ordinal) ? FakeEmbeddingProvider.Direction(1, 0)
        : text.Contains("marker-alpha", StringComparison.Ordinal) ? FakeEmbeddingProvider.Direction(3, 4)
        : text.Contains("marker-beta", StringComparison.Ordinal) ? FakeEmbeddingProvider.Direction(0, 1)
        : text.Contains("marker-gamma", StringComparison.Ordinal) ? FakeEmbeddingProvider.Direction(-1, 0)
        : FakeEmbeddingProvider.Direction(1, 1);

    private static WebApplicationFactory<Program> WithProvider(WebApplicationFactory<Program> factory, FakeEmbeddingProvider fake, string? splitPath = null) =>
        factory.WithWebHostBuilder(b =>
        {
            b.ConfigureTestServices(s =>
            {
                s.RemoveAll<IEmbeddingProvider>();
                s.AddSingleton<IEmbeddingProvider>(fake);
            });
            if (splitPath is not null)
            {
                b.UseSetting("Matching:SplitFile", splitPath);
            }
        });

    private static async Task<Guid> PostIdAsync(HttpClient client, string path, object body, CancellationToken ct)
    {
        using var r = await client.PostAsJsonAsync(path, body, ct);
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await ReadJsonAsync(r, ct)).GetProperty("id").GetGuid();
    }

    private static async Task<JsonElement> MatchOkAsync(HttpClient client, Guid project, string strategy, CancellationToken ct, int topK = 5)
    {
        using var r = await client.PostAsJsonAsync("/api/matches", new { projectId = project, strategy, topK }, ct);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        return await ReadJsonAsync(r, ct);
    }

    private sealed record Fixture(Guid Java, Guid Spring, Guid Kafka, Guid HalfMatch, Guid FullPreferred, Guid Project);

    /// <summary>e1 "Half Match": B = .725, S = .8, H = .755. e2 "Full Preferred": B = .85, S = .5, H = .71. "No Java" is ineligible.</summary>
    private static async Task<Fixture> SeedAsync(HttpClient client, CancellationToken ct)
    {
        var java = await CreateSkillAsync(client, "Java", ct);
        var spring = await CreateSkillAsync(client, "Spring Boot", ct);
        var kafka = await CreateSkillAsync(client, "Apache Kafka", ct);
        var e1 = await PostIdAsync(client, "/api/employees", Employee("Half Match", [java, spring], 2.5m, "marker-alpha profile"), ct);
        var e2 = await PostIdAsync(client, "/api/employees", Employee("Full Preferred", [java, spring, kafka], null, "marker-beta profile"), ct);
        await PostIdAsync(client, "/api/employees", Employee("No Java", [kafka], 9m, "marker-alpha other"), ct);
        var project = await PostIdAsync(client, "/api/projects", Project([java], [spring, kafka]), ct);
        return new Fixture(java, spring, kafka, e1, e2, project);
    }

    private static List<JsonElement> Column(JsonElement body, string name) =>
        body.GetProperty("columns").GetProperty(name).GetProperty("results").EnumerateArray().ToList();

    [Fact]
    public async Task Hand_calculated_semantic_hybrid_and_compare_scores_via_real_pgvector()
    {
        var ct = TestContext.Current.CancellationToken;
        await ResetDomainTablesAsync(database, ct);
        var fake = new FakeEmbeddingProvider { VectorFor = Vectors };
        await using var baseFactory = CreateFactory(database);
        await using var factory = WithProvider(baseFactory, fake);
        using var client = factory.CreateClient();
        var f = await SeedAsync(client, ct);

        var compare = await MatchOkAsync(client, f.Project, "compare", ct);
        Assert.Equal("compare", compare.GetProperty("effectiveStrategy").GetString());
        Assert.Equal("ok", compare.GetProperty("status").GetString());
        Assert.Empty(compare.GetProperty("results").EnumerateArray());
        var config = compare.GetProperty("config");
        Assert.Equal(0.60m, config.GetProperty("structuredWeight").GetDecimal());
        Assert.Equal("embeddinggemma:latest", config.GetProperty("model").GetString());
        Assert.Equal(FakeEmbeddingProvider.Digest, config.GetProperty("modelDigest").GetString());
        Assert.Equal("tmpl-v1", config.GetProperty("templateVersion").GetString());
        Assert.Equal(2, compare.GetProperty("eligibleCount").GetInt32());

        var baseline = Column(compare, "baseline");
        var hybrid = Column(compare, "hybrid");
        var semantic = Column(compare, "semantic");
        Assert.Equal([f.FullPreferred, f.HalfMatch], baseline.Select(r => r.GetProperty("employeeId").GetGuid()));
        Assert.Equal([f.HalfMatch, f.FullPreferred], hybrid.Select(r => r.GetProperty("employeeId").GetGuid()));
        Assert.Equal([f.HalfMatch, f.FullPreferred], semantic.Select(r => r.GetProperty("employeeId").GetGuid()));

        // Half Match: c = 3/5 = 0.6, S = 0.8, B = .725 → H = .60·.725 + .40·.8 = .435 + .32 = .755.
        var h1 = hybrid[0];
        Assert.Equal(75.5, (double)h1.GetProperty("score").GetDecimal(), 9);
        Assert.Equal(72.5m, h1.GetProperty("structuredScore").GetDecimal());
        Assert.Equal(80.0, h1.GetProperty("semanticScore").GetDouble(), 9);
        Assert.Equal(0.4, h1.GetProperty("semantic").GetProperty("cosineDistance").GetDouble(), 9);
        Assert.Equal(0.6, h1.GetProperty("semantic").GetProperty("cosineSimilarity").GetDouble(), 9);
        var hd = h1.GetProperty("hybrid");
        Assert.Equal(43.5, (double)hd.GetProperty("structuredPoints").GetDecimal(), 9);
        Assert.Equal(32.0, (double)hd.GetProperty("semanticPoints").GetDecimal(), 9);
        Assert.Equal(45m, h1.GetProperty("components").GetProperty("contributions").GetProperty("required").GetDecimal()); // baseline points stay distinct
        var ranks = h1.GetProperty("ranks");
        Assert.Equal(2, ranks.GetProperty("baseline").GetInt32());
        Assert.Equal(1, ranks.GetProperty("hybrid").GetInt32());
        Assert.Equal(1, ranks.GetProperty("semantic").GetInt32());
        Assert.Equal(2, ranks.GetProperty("poolSize").GetInt32());
        Assert.Contains("Hybrid 75.5 / 100 = 0.60 × structured 72.50 + 0.40 × semantic 80.00", h1.GetProperty("explanation").GetString(), StringComparison.Ordinal);

        // Full Preferred: c = 0, S = .5, B = .85 → H = .51 + .20 = .71.
        Assert.Equal(71.0, (double)hybrid[1].GetProperty("score").GetDecimal(), 9);
        Assert.Equal(50.0, semantic[1].GetProperty("score").GetDecimal() is var s2 ? (double)s2 : 0, 9);
        Assert.Equal(JsonValueKind.Null, baseline[0].GetProperty("hybrid").ValueKind); // baseline column carries no hybrid points

        // Single strategies agree with the compare columns (same snapshot rules, same pool).
        var hybridOnly = await MatchOkAsync(client, f.Project, "hybrid", ct);
        Assert.Equal("hybrid", hybridOnly.GetProperty("effectiveStrategy").GetString());
        Assert.Equal(hybrid.Select(r => r.GetProperty("employeeId").GetGuid()), hybridOnly.GetProperty("results").EnumerateArray().Select(r => r.GetProperty("employeeId").GetGuid()));
        var semanticOnly = await MatchOkAsync(client, f.Project, "semantic", ct);
        Assert.Equal(80.0, (double)semanticOnly.GetProperty("results")[0].GetProperty("score").GetDecimal(), 9);
        var baselineOnly = await MatchOkAsync(client, f.Project, "baseline", ct);
        Assert.Equal(baseline.Select(r => r.GetProperty("employeeId").GetGuid()), baselineOnly.GetProperty("results").EnumerateArray().Select(r => r.GetProperty("employeeId").GetGuid()));
    }

    [Fact]
    public async Task Unchanged_vectors_are_reused_and_edits_or_skill_renames_regenerate_only_affected_vectors()
    {
        var ct = TestContext.Current.CancellationToken;
        await ResetDomainTablesAsync(database, ct);
        var fake = new FakeEmbeddingProvider { VectorFor = Vectors };
        await using var baseFactory = CreateFactory(database);
        await using var factory = WithProvider(baseFactory, fake);
        using var client = factory.CreateClient();
        var f = await SeedAsync(client, ct);

        var cold = (await MatchOkAsync(client, f.Project, "compare", ct)).GetProperty("embedding");
        Assert.Equal(3, cold.GetProperty("generated").GetInt32()); // 2 eligible employees + 1 project; the ineligible one is not embedded
        Assert.Equal(1, cold.GetProperty("generationRequests").GetInt32());
        Assert.Equal(2, cold.GetProperty("identityRequests").GetInt32());

        var warm = (await MatchOkAsync(client, f.Project, "compare", ct)).GetProperty("embedding");
        Assert.Equal(0, warm.GetProperty("generated").GetInt32());
        Assert.Equal(3, warm.GetProperty("reused").GetInt32());
        Assert.Equal(0, warm.GetProperty("generationRequests").GetInt32());
        Assert.Equal(1, warm.GetProperty("identityRequests").GetInt32()); // warm: identity verified, nothing generated
        Assert.Equal(1, fake.GenerationRequests);

        // Employee profile edit → only that employee.
        using (var put = await client.PutAsJsonAsync($"/api/employees/{f.HalfMatch}", Employee("Half Match", [f.Java, f.Spring], 2.5m, "marker-alpha edited profile"), ct))
        {
            Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        }

        var afterEdit = (await MatchOkAsync(client, f.Project, "hybrid", ct)).GetProperty("embedding");
        Assert.Equal(1, afterEdit.GetProperty("generated").GetInt32());
        Assert.Equal(2, afterEdit.GetProperty("reused").GetInt32());

        // Project description edit → only the project.
        using (var put = await client.PutAsJsonAsync($"/api/projects/{f.Project}", Project([f.Java], [f.Spring, f.Kafka], "Fixture ledger project, edited."), ct))
        {
            Assert.Equal(HttpStatusCode.OK, put.StatusCode);
        }

        var afterProjectEdit = (await MatchOkAsync(client, f.Project, "hybrid", ct)).GetProperty("embedding");
        Assert.Equal(1, afterProjectEdit.GetProperty("generated").GetInt32());

        // Canonical skill rename (Spring is held by both employees and preferred by the project) → all three.
        await using (var db = database.CreateAppContext())
        {
            await db.Database.ExecuteSqlAsync($"UPDATE skills SET canonical_name = 'Spring Framework' WHERE id = {f.Spring}", ct);
        }

        var afterRename = (await MatchOkAsync(client, f.Project, "hybrid", ct)).GetProperty("embedding");
        Assert.Equal(3, afterRename.GetProperty("generated").GetInt32());
        Assert.Contains(fake.ReceivedTexts, t => t.Contains("Spring Framework", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Invalid_or_incompatible_cached_vectors_are_never_used()
    {
        var ct = TestContext.Current.CancellationToken;
        await ResetDomainTablesAsync(database, ct);
        var fake = new FakeEmbeddingProvider { VectorFor = Vectors };
        await using var baseFactory = CreateFactory(database);
        await using var factory = WithProvider(baseFactory, fake);
        using var client = factory.CreateClient();
        var f = await SeedAsync(client, ct);
        await MatchOkAsync(client, f.Project, "compare", ct);

        // Corrupt one cached vector (zero norm) and another's digest; the provider now refuses to regenerate them.
        await using (var db = database.CreateAppContext())
        {
            await db.Database.ExecuteSqlAsync($"UPDATE employee_embeddings SET embedding = array_fill(0, ARRAY[768])::vector WHERE employee_id = {f.HalfMatch}", ct);
            await db.Database.ExecuteSqlAsync($"UPDATE employee_embeddings SET model_digest = 'sha256:0000' WHERE employee_id = {f.FullPreferred}", ct);
        }

        fake.VectorFor = _ => null;
        var hybrid = await MatchOkAsync(client, f.Project, "hybrid", ct);
        Assert.Equal("fallback", hybrid.GetProperty("status").GetString());
        Assert.Equal(2, hybrid.GetProperty("embedding").GetProperty("failed").GetInt32());

        fake.VectorFor = Vectors;
        var healed = await MatchOkAsync(client, f.Project, "hybrid", ct);
        Assert.Equal("ok", healed.GetProperty("status").GetString());
        Assert.Equal(2, healed.GetProperty("embedding").GetProperty("generated").GetInt32());
    }

    [Fact]
    public async Task Embedding_failures_fall_back_truthfully_for_hybrid_semantic_and_compare()
    {
        var ct = TestContext.Current.CancellationToken;
        await ResetDomainTablesAsync(database, ct);
        var fake = new FakeEmbeddingProvider { VectorFor = t => t.Contains("marker-beta", StringComparison.Ordinal) ? null : Vectors(t) };
        await using var baseFactory = CreateFactory(database);
        await using var factory = WithProvider(baseFactory, fake);
        using var client = factory.CreateClient();
        var f = await SeedAsync(client, ct);

        // One input-specific failure (e.g. InputTooLong) → hybrid falls back entirely; never a partial semantic ranking.
        var hybrid = await MatchOkAsync(client, f.Project, "hybrid", ct);
        Assert.Equal("hybrid", hybrid.GetProperty("requestedStrategy").GetString());
        Assert.Equal("baseline", hybrid.GetProperty("effectiveStrategy").GetString());
        Assert.Equal("fallback", hybrid.GetProperty("status").GetString());
        Assert.Equal([f.FullPreferred, f.HalfMatch], hybrid.GetProperty("results").EnumerateArray().Select(r => r.GetProperty("employeeId").GetGuid()));
        Assert.All(hybrid.GetProperty("results").EnumerateArray(), r => Assert.Equal(JsonValueKind.Null, r.GetProperty("semanticScore").ValueKind));
        Assert.Contains(hybrid.GetProperty("warnings").EnumerateArray(), w => w.GetString()!.Contains("not hybrid results", StringComparison.Ordinal));
        var failure = Assert.Single(hybrid.GetProperty("embedding").GetProperty("failures").EnumerateArray());
        Assert.Equal(f.FullPreferred, failure.GetProperty("entityId").GetGuid());
        Assert.Equal(EmbeddingFailures.InputTooLong, failure.GetProperty("category").GetString());

        using (var semantic = await client.PostAsJsonAsync("/api/matches", new { projectId = f.Project, strategy = "semantic" }, ct))
        {
            Assert.Equal(HttpStatusCode.ServiceUnavailable, semantic.StatusCode);
            Assert.Equal("semanticUnavailable", (await ReadJsonAsync(semantic, ct)).GetProperty("code").GetString());
        }

        var compare = await MatchOkAsync(client, f.Project, "compare", ct);
        Assert.Equal("semanticUnavailable", compare.GetProperty("status").GetString());
        Assert.Equal("ok", compare.GetProperty("columns").GetProperty("baseline").GetProperty("status").GetString());
        Assert.Equal(2, Column(compare, "baseline").Count);
        foreach (var name in new[] { "hybrid", "semantic" })
        {
            var column = compare.GetProperty("columns").GetProperty(name);
            Assert.Equal("unavailable", column.GetProperty("status").GetString());
            Assert.Empty(column.GetProperty("results").EnumerateArray()); // baseline is never repeated as hybrid
            Assert.NotEmpty(column.GetProperty("warnings").EnumerateArray());
        }

        // Provider-wide outage: no generation request at all; same truthful behavior; baseline still works.
        var outage = new FakeEmbeddingProvider { VectorFor = Vectors, ProviderWideFailure = EmbeddingFailures.ProviderUnavailable };
        await using var outageFactory = WithProvider(baseFactory, outage);
        using var outageClient = outageFactory.CreateClient();
        await ResetDomainTablesAsync(database, ct);
        var g = await SeedAsync(outageClient, ct);
        var down = await MatchOkAsync(outageClient, g.Project, "hybrid", ct);
        Assert.Equal("fallback", down.GetProperty("status").GetString());
        Assert.Equal(0, outage.GenerationRequests);
        Assert.Contains(down.GetProperty("embedding").GetProperty("failures").EnumerateArray(), x => x.GetProperty("category").GetString() == EmbeddingFailures.ProviderUnavailable);
        Assert.Equal("ok", (await MatchOkAsync(outageClient, g.Project, "baseline", ct)).GetProperty("status").GetString());
    }

    [Theory]
    [InlineData(null)] // identity still correct
    [InlineData(EmbeddingFailures.ProviderUnavailable)] // Ollama became unavailable
    [InlineData(EmbeddingFailures.ModelDigestMismatch)] // installed model digest no longer matches
    public async Task Populated_valid_cache_is_used_only_after_the_pinned_identity_is_verified(string? failure)
    {
        var ct = TestContext.Current.CancellationToken;
        await ResetDomainTablesAsync(database, ct);
        var fake = new FakeEmbeddingProvider { VectorFor = Vectors };
        await using var baseFactory = CreateFactory(database);
        await using var factory = WithProvider(baseFactory, fake);
        using var client = factory.CreateClient();
        var f = await SeedAsync(client, ct);
        Assert.Equal("ok", (await MatchOkAsync(client, f.Project, "compare", ct)).GetProperty("status").GetString()); // populate the cache
        var generationBefore = fake.GenerationRequests;
        var identityBefore = fake.IdentityRequests;

        fake.ProviderWideFailure = failure; // the cached vectors themselves stay valid and current

        var hybrid = await MatchOkAsync(client, f.Project, "hybrid", ct);
        var compare = await MatchOkAsync(client, f.Project, "compare", ct);
        using var semantic = await client.PostAsJsonAsync("/api/matches", new { projectId = f.Project, strategy = "semantic" }, ct);
        var baseline = await MatchOkAsync(client, f.Project, "baseline", ct);
        Assert.Equal(generationBefore, fake.GenerationRequests); // warm requests never generate
        Assert.Equal(identityBefore + 3, fake.IdentityRequests); // one identity lookup per semantic request; none for baseline
        Assert.Equal(0, hybrid.GetProperty("embedding").GetProperty("generationRequests").GetInt32());
        Assert.Equal(1, hybrid.GetProperty("embedding").GetProperty("identityRequests").GetInt32());
        Assert.Equal("ok", baseline.GetProperty("status").GetString());

        if (failure is null)
        {
            Assert.Equal("hybrid", hybrid.GetProperty("effectiveStrategy").GetString());
            Assert.Equal("ok", hybrid.GetProperty("status").GetString());
            Assert.Equal(3, hybrid.GetProperty("embedding").GetProperty("reused").GetInt32());
            Assert.Equal("ok", compare.GetProperty("status").GetString());
            Assert.Equal(HttpStatusCode.OK, semantic.StatusCode);
            return;
        }

        Assert.Equal("baseline", hybrid.GetProperty("effectiveStrategy").GetString());
        Assert.Equal("fallback", hybrid.GetProperty("status").GetString());
        Assert.All(hybrid.GetProperty("results").EnumerateArray(), r => Assert.Equal(JsonValueKind.Null, r.GetProperty("semanticScore").ValueKind));
        Assert.All(hybrid.GetProperty("embedding").GetProperty("failures").EnumerateArray(), x => Assert.Equal(failure, x.GetProperty("category").GetString()));
        Assert.Equal(3, hybrid.GetProperty("embedding").GetProperty("failed").GetInt32());

        Assert.Equal("semanticUnavailable", compare.GetProperty("status").GetString());
        Assert.Equal(2, Column(compare, "baseline").Count);
        Assert.Equal("unavailable", compare.GetProperty("columns").GetProperty("hybrid").GetProperty("status").GetString());
        Assert.Empty(Column(compare, "hybrid"));
        Assert.Empty(Column(compare, "semantic"));

        Assert.Equal(HttpStatusCode.ServiceUnavailable, semantic.StatusCode);
        Assert.Equal("semanticUnavailable", (await ReadJsonAsync(semantic, ct)).GetProperty("code").GetString());
    }

    [Theory]
    [InlineData("employee")]
    [InlineData("project")]
    [InlineData("skill")]
    public async Task Concurrent_source_changes_during_generation_are_detected_and_retried_once(string change)
    {
        var ct = TestContext.Current.CancellationToken;
        await ResetDomainTablesAsync(database, ct);
        var fake = new FakeEmbeddingProvider { VectorFor = Vectors };
        await using var baseFactory = CreateFactory(database);
        await using var factory = WithProvider(baseFactory, fake);
        using var client = factory.CreateClient();
        var f = await SeedAsync(client, ct);

        Task Edit(string suffix) => Task.Run(async () =>
        {
            await using var db = database.CreateAppContext();
            _ = change switch
            {
                "employee" => await db.Database.ExecuteSqlAsync($"UPDATE employees SET summary = {"marker-alpha concurrent " + suffix} WHERE id = {f.HalfMatch}", ct),
                "project" => await db.Database.ExecuteSqlAsync($"UPDATE projects SET description = {"Fixture ledger concurrent " + suffix} WHERE id = {f.Project}", ct),
                _ => await db.Database.ExecuteSqlAsync($"UPDATE skills SET canonical_name = {"Spring " + suffix} WHERE id = {f.Spring}", ct),
            };
        }, ct);

        fake.DuringGeneration = () => Edit("one");
        var body = await MatchOkAsync(client, f.Project, "hybrid", ct);
        Assert.Equal("ok", body.GetProperty("status").GetString());
        Assert.True(body.GetProperty("embedding").GetProperty("snapshotRetried").GetBoolean());
        var settled = (await MatchOkAsync(client, f.Project, "hybrid", ct)).GetProperty("embedding");
        Assert.Equal(0, settled.GetProperty("generated").GetInt32()); // stored hashes match the edited sources

        // Changes on every attempt: after one bounded retry the request falls back instead of looping.
        await Edit("stale-first"); // make a refresh necessary so generation (and the edit hook) runs on both attempts
        fake.DuringGeneration = async () =>
        {
            await Edit("two");
            fake.DuringGeneration = () => Edit("three");
        };
        var unstable = await MatchOkAsync(client, f.Project, "hybrid", ct);
        Assert.Equal("fallback", unstable.GetProperty("status").GetString());
        Assert.True(unstable.GetProperty("embedding").GetProperty("snapshotRetried").GetBoolean());
    }

    [Fact]
    public async Task No_eligible_candidates_make_no_provider_calls()
    {
        var ct = TestContext.Current.CancellationToken;
        await ResetDomainTablesAsync(database, ct);
        var fake = new FakeEmbeddingProvider { ThrowIfCalled = true };
        await using var baseFactory = CreateFactory(database);
        await using var factory = WithProvider(baseFactory, fake);
        using var client = factory.CreateClient();
        var rust = await CreateSkillAsync(client, "Rust", ct);
        await PostIdAsync(client, "/api/employees", Employee("Near Miss", [rust], 6m, "marker-alpha"), ct);
        var project = await PostIdAsync(client, "/api/projects", Project([rust], [], minimumYears: 8m), ct);

        foreach (var strategy in new[] { "semantic", "hybrid", "compare" })
        {
            var body = await MatchOkAsync(client, project, strategy, ct);
            Assert.Equal("noEligibleCandidates", body.GetProperty("status").GetString());
            Assert.Equal(1, body.GetProperty("excludedCount").GetInt32());
            Assert.Equal(1, body.GetProperty("excludedByGate").GetProperty("experienceBelowMinimum").GetInt32());
            Assert.Equal(0, body.GetProperty("embedding").GetProperty("generationRequests").GetInt32());
            if (strategy == "compare")
            {
                Assert.All(new[] { "baseline", "hybrid", "semantic" }, c => Assert.Empty(Column(body, c)));
            }
        }

        Assert.Equal(0, fake.GenerationRequests);
        Assert.Equal(0, fake.IdentityRequests);
    }

    [Fact]
    public async Task Baseline_requests_make_zero_embedding_and_identity_calls()
    {
        var ct = TestContext.Current.CancellationToken;
        await ResetDomainTablesAsync(database, ct);
        var ollama = new CountingFakeOllamaClient(); // health client (TEST-ONLY)
        var fake = new FakeEmbeddingProvider { ThrowIfCalled = true }; // fails the request if baseline touches it
        await using var baseFactory = new HealthApiFactory(database.ConnectionString, ollama);
        await using var factory = WithProvider(baseFactory, fake);
        using var client = factory.CreateClient();
        await ((HealthApiFactory)baseFactory).WaitForStartupVerificationAsync(ct);
        var f = await SeedAsync(client, ct);
        var embedBefore = ollama.EmbedCalls;
        var tagsBefore = ollama.ListModelsCalls;

        for (var i = 0; i < 3; i++)
        {
            Assert.Equal("ok", (await MatchOkAsync(client, f.Project, "baseline", ct)).GetProperty("status").GetString());
        }

        Assert.Equal(0, fake.GenerationRequests);
        Assert.Equal(0, fake.IdentityRequests);
        Assert.Equal(embedBefore, ollama.EmbedCalls);
        Assert.Equal(tagsBefore, ollama.ListModelsCalls);
    }

    [Fact]
    public async Task Held_out_projects_get_no_rankings_or_query_embeddings_for_any_strategy_or_refresh()
    {
        var ct = TestContext.Current.CancellationToken;
        await ResetDomainTablesAsync(database, ct);
        var splitDir = Directory.CreateTempSubdirectory("skillmatch-split-");
        try
        {
            var fake = new FakeEmbeddingProvider { VectorFor = Vectors };
            await using var baseFactory = CreateFactory(database);
            await using var setup = WithProvider(baseFactory, fake);
            using var setupClient = setup.CreateClient();
            var f = await SeedAsync(setupClient, ct);
            var locked = await PostIdAsync(setupClient, "/api/projects", Project([f.Java], [], "locked-marker held-out fixture"), ct);
            var splitPath = Path.Combine(splitDir.FullName, "split.json");
            await File.WriteAllTextAsync(splitPath,
                $$"""{"datasetVersion":"fixture","dev":[{"key":"fixture-dev","id":"{{f.Project}}"}],"test":[{"key":"fixture-test","id":"{{locked}}"}]}""", ct);
            await using var factory = WithProvider(baseFactory, fake, splitPath);
            using var client = factory.CreateClient();

            foreach (var strategy in new[] { "baseline", "semantic", "hybrid", "compare" })
            {
                using var r = await client.PostAsJsonAsync("/api/matches", new { projectId = locked, strategy }, ct);
                Assert.Equal(HttpStatusCode.Conflict, r.StatusCode);
                Assert.Equal("heldOutProjectLocked", (await ReadJsonAsync(r, ct)).GetProperty("code").GetString());
            }

            using (var targeted = await client.PostAsJsonAsync("/api/embeddings/refresh", new { entityType = "project", entityId = locked }, ct))
            {
                Assert.Equal(HttpStatusCode.Conflict, targeted.StatusCode);
            }

            using (var bulk = await client.PostAsJsonAsync("/api/embeddings/refresh", new { }, ct))
            {
                Assert.Equal(HttpStatusCode.OK, bulk.StatusCode);
                var report = await ReadJsonAsync(bulk, ct);
                Assert.DoesNotContain(report.GetProperty("results").EnumerateArray(), x => x.GetProperty("entityId").GetGuid() == locked);
            }

            Assert.DoesNotContain(fake.ReceivedTexts, t => t.Contains("locked-marker", StringComparison.Ordinal));
            await using (var db = database.CreateAppContext())
            {
                Assert.False(await db.ProjectEmbeddings.AnyAsync(p => p.ProjectId == locked, ct));
            }

            // Invalid guard configuration fails closed for semantic matching and refresh too.
            await using var broken = baseFactory.WithWebHostBuilder(b => b.UseSetting("Matching:SplitFile", "data/evaluation/v1/missing.json"));
            using var brokenClient = broken.CreateClient();
            using (var r = await brokenClient.PostAsJsonAsync("/api/matches", new { projectId = f.Project, strategy = "hybrid" }, ct))
            {
                Assert.Equal(HttpStatusCode.ServiceUnavailable, r.StatusCode);
            }

            using (var r = await brokenClient.PostAsJsonAsync("/api/embeddings/refresh", new { }, ct))
            {
                Assert.Equal(HttpStatusCode.ServiceUnavailable, r.StatusCode);
            }
        }
        finally
        {
            splitDir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Refresh_endpoint_targets_and_bulk_refreshes_with_validation()
    {
        var ct = TestContext.Current.CancellationToken;
        await ResetDomainTablesAsync(database, ct);
        var fake = new FakeEmbeddingProvider { VectorFor = Vectors };
        await using var baseFactory = CreateFactory(database);
        await using var factory = WithProvider(baseFactory, fake);
        using var client = factory.CreateClient();
        var f = await SeedAsync(client, ct);

        var one = await ReadJsonAsync(await client.PostAsJsonAsync("/api/embeddings/refresh", new { entityType = "employee", entityId = f.HalfMatch }, ct), ct);
        Assert.Equal(1, one.GetProperty("generated").GetInt32());
        var again = await ReadJsonAsync(await client.PostAsJsonAsync("/api/embeddings/refresh", new { entityType = "employee", entityId = f.HalfMatch }, ct), ct);
        Assert.Equal(0, again.GetProperty("generated").GetInt32());
        Assert.Equal("skipped", again.GetProperty("results")[0].GetProperty("status").GetString());

        var bulk = await ReadJsonAsync(await client.PostAsJsonAsync("/api/embeddings/refresh", new { }, ct), ct);
        Assert.Equal(4, bulk.GetProperty("requested").GetInt32()); // 3 employees + 1 project
        Assert.Equal(3, bulk.GetProperty("generated").GetInt32());
        Assert.Equal(1, bulk.GetProperty("reused").GetInt32());
        Assert.Equal("tmpl-v1", bulk.GetProperty("identity").GetProperty("templateVersion").GetString());

        using (var missing = await client.PostAsJsonAsync("/api/embeddings/refresh", new { entityType = "project", entityId = Guid.NewGuid() }, ct))
        {
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        }

        using var bad = await client.PostAsJsonAsync("/api/embeddings/refresh", new { entityType = "skill", entityId = f.Java }, ct);
        Assert.Equal(HttpStatusCode.BadRequest, bad.StatusCode);
    }

    [Fact]
    public async Task Cancellation_propagates_and_writes_nothing()
    {
        var ct = TestContext.Current.CancellationToken;
        await ResetDomainTablesAsync(database, ct);
        var release = new TaskCompletionSource();
        var fake = new FakeEmbeddingProvider { VectorFor = Vectors };
        await using var baseFactory = CreateFactory(database);
        await using var factory = WithProvider(baseFactory, fake);
        using var client = factory.CreateClient();
        var f = await SeedAsync(client, ct);
        fake.Block = release.Task;

        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        await using var scope = factory.Services.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<MatchingService>();
        var running = service.ComputeAsync(f.Project, includeSemantic: true, cts.Token);
        await cts.CancelAsync();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => running);
        release.SetResult();

        await using var db = database.CreateAppContext();
        Assert.Equal(0, await db.EmployeeEmbeddings.CountAsync(ct));
        Assert.Equal(0, await db.ProjectEmbeddings.CountAsync(ct));
    }

    [Fact]
    public async Task Concurrent_cold_requests_generate_each_vector_once()
    {
        var ct = TestContext.Current.CancellationToken;
        await ResetDomainTablesAsync(database, ct);
        var release = new TaskCompletionSource();
        var fake = new FakeEmbeddingProvider { VectorFor = Vectors };
        await using var baseFactory = CreateFactory(database);
        await using var factory = WithProvider(baseFactory, fake);
        using var client = factory.CreateClient();
        var f = await SeedAsync(client, ct);
        fake.Block = release.Task;

        var first = MatchOkAsync(client, f.Project, "compare", ct);
        var second = MatchOkAsync(client, f.Project, "compare", ct);
        await Task.Delay(200, ct);
        release.SetResult();
        var results = await Task.WhenAll(first, second);

        Assert.All(results, r => Assert.Equal("ok", r.GetProperty("status").GetString()));
        Assert.Equal(3, fake.ReceivedTexts.Count); // the second request waited at the gate, then reused the vectors
        Assert.Equal(3, results.Sum(r => r.GetProperty("embedding").GetProperty("generated").GetInt32()));
    }

    [Fact]
    public async Task Full_pool_is_ranked_before_top_k_for_every_strategy()
    {
        var ct = TestContext.Current.CancellationToken;
        await ResetDomainTablesAsync(database, ct);
        var fake = new FakeEmbeddingProvider { VectorFor = Vectors };
        await using var baseFactory = CreateFactory(database);
        await using var factory = WithProvider(baseFactory, fake);
        using var client = factory.CreateClient();
        var java = await CreateSkillAsync(client, "Java", ct);
        var gamma = await PostIdAsync(client, "/api/employees", Employee("Gamma", [java], 5m, "marker-gamma"), ct);
        var alpha = await PostIdAsync(client, "/api/employees", Employee("Alpha", [java], 5m, "marker-alpha"), ct);
        var beta = await PostIdAsync(client, "/api/employees", Employee("Beta", [java], 5m, "marker-beta"), ct);
        var project = await PostIdAsync(client, "/api/projects", Project([java], []), ct);

        var body = await MatchOkAsync(client, project, "compare", ct, topK: 1);
        Assert.Equal(3, body.GetProperty("eligibleCount").GetInt32());
        var hybridTop = Assert.Single(Column(body, "hybrid"));
        Assert.Equal(alpha, hybridTop.GetProperty("employeeId").GetGuid()); // S: alpha .8 > beta .5 > gamma 0; all B equal
        Assert.Equal(3, hybridTop.GetProperty("ranks").GetProperty("poolSize").GetInt32());
        var baselineTop = Assert.Single(Column(body, "baseline"));
        Assert.Equal(3, baselineTop.GetProperty("tieSize").GetInt32()); // three equal B values, whole pool
        var expectedBaselineFirst = new[] { gamma, alpha, beta }.Select(id => id.ToString("D")).Order(StringComparer.Ordinal).First();
        Assert.Equal(expectedBaselineFirst, baselineTop.GetProperty("employeeId").GetString());
        var semanticTop = Assert.Single(Column(body, "semantic"));
        Assert.Equal(alpha, semanticTop.GetProperty("employeeId").GetGuid());
        Assert.Equal(0.0, (double)(await MatchOkAsync(client, project, "semantic", ct, topK: 3)).GetProperty("results")[2].GetProperty("score").GetDecimal(), 9);
    }
}
