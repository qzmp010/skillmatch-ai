using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using SkillMatch.IntegrationTests.Health;
using SkillMatch.IntegrationTests.Infrastructure;
using static SkillMatch.IntegrationTests.Infrastructure.DomainTestSupport;

namespace SkillMatch.IntegrationTests.Domain;

/// <summary>
/// SM-03 baseline matching API against the guarded <c>skillmatch_test</c> database, with independent fixtures
/// created here (never the canonical dataset, never held-out test projects).
/// </summary>
[Collection(TestDatabaseDefinition.Name)]
public sealed class MatchApiTests(TestDatabase database)
{
    private static object Employee(string name, Guid[] skills, decimal? totalYears, string availability = "Available") => new
    {
        displayName = name,
        title = "Engineer",
        department = (string?)null,
        summary = "Fictional profile.",
        experienceText = "Fictional experience.",
        totalYears,
        availability,
        skills = skills.Select(id => new { skillId = id, proficiency = (int?)null, years = (decimal?)null, evidence = (string?)null, source = "manual" }).ToArray(),
        certifications = Array.Empty<object>(),
    };

    private static object Project(Guid[] required, Guid[] preferred, decimal? minimumYears = null, bool availabilityRequired = false, string status = "Draft") => new
    {
        name = "Fixture Project",
        description = "Fictional matching fixture.",
        minimumYears,
        availabilityRequired,
        status,
        startDate = (string?)null,
        endDate = (string?)null,
        skills = required.Select(id => new { skillId = id, kind = "Required", notes = (string?)null })
            .Concat(preferred.Select(id => new { skillId = id, kind = "Preferred", notes = (string?)null })).ToArray(),
    };

    private static async Task<Guid> PostIdAsync(HttpClient client, string path, object body, CancellationToken ct)
    {
        using var r = await client.PostAsJsonAsync(path, body, ct);
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
        return (await ReadJsonAsync(r, ct)).GetProperty("id").GetGuid();
    }

    private static Task<HttpResponseMessage> MatchAsync(HttpClient client, object body, CancellationToken ct) =>
        client.PostAsJsonAsync("/api/matches", body, ct);

    [Fact]
    public async Task Baseline_returns_hand_calculated_scores_and_the_full_contract()
    {
        var ct = TestContext.Current.CancellationToken;
        await ResetDomainTablesAsync(database, ct);
        await using var factory = CreateFactory(database);
        using var client = factory.CreateClient();
        var java = await CreateSkillAsync(client, "Java", ct);
        var spring = await CreateSkillAsync(client, "Spring Boot", ct);
        var kafka = await CreateSkillAsync(client, "Apache Kafka", ct);

        var e1 = await PostIdAsync(client, "/api/employees", Employee("Half Match", [java, spring], 2.5m, "Partial"), ct);
        var e2 = await PostIdAsync(client, "/api/employees", Employee("Full Preferred", [java, spring, kafka], null), ct);
        await PostIdAsync(client, "/api/employees", Employee("No Java", [kafka], 9m), ct);
        var archived = await PostIdAsync(client, "/api/employees", Employee("Archived Java", [java, spring, kafka], 9m), ct);
        (await client.DeleteAsync(new Uri($"/api/employees/{archived}", UriKind.Relative), ct)).Dispose();
        var project = await PostIdAsync(client, "/api/projects", Project([java], [spring, kafka]), ct);

        using var response = await MatchAsync(client, new { projectId = project, strategy = "baseline" }, ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadJsonAsync(response, ct);

        Assert.Equal("baseline", body.GetProperty("requestedStrategy").GetString());
        Assert.Equal("baseline", body.GetProperty("effectiveStrategy").GetString());
        Assert.Equal("ok", body.GetProperty("status").GetString());
        Assert.Equal(project, body.GetProperty("projectId").GetGuid());
        Assert.Equal(3, body.GetProperty("candidateCount").GetInt32()); // archived employee is outside the pool
        Assert.Equal(2, body.GetProperty("eligibleCount").GetInt32());
        Assert.Equal(1, body.GetProperty("excludedCount").GetInt32());
        Assert.Equal(1, body.GetProperty("excludedByGate").GetProperty("missingRequiredSkill").GetInt32());
        var config = body.GetProperty("config");
        Assert.Equal("scoring-v1", config.GetProperty("scoringVersion").GetString());
        Assert.Equal("eligibility-v1", config.GetProperty("eligibilityVersion").GetString());
        Assert.Equal(0.45m, config.GetProperty("weights").GetProperty("required").GetDecimal());
        Assert.Equal(5m, config.GetProperty("targetYears").GetDecimal());
        Assert.Equal(5, config.GetProperty("k").GetInt32());
        Assert.Equal(JsonValueKind.Null, config.GetProperty("structuredWeight").ValueKind);
        Assert.Equal(JsonValueKind.Null, config.GetProperty("modelDigest").ValueKind);
        Assert.True(body.GetProperty("timing").GetProperty("totalMs").GetDecimal() >= 0);

        var results = body.GetProperty("results").EnumerateArray().ToList();
        Assert.Equal([e2, e1], results.Select(r => r.GetProperty("employeeId").GetGuid()));
        // e2: R = 1, P = 1, E = 0 (unknown years) → 85. e1: P = .5, E = 2.5/5 → 72.5.
        Assert.Equal(85m, results[0].GetProperty("score").GetDecimal());
        Assert.Equal(72.5m, results[1].GetProperty("score").GetDecimal());
        var r1 = results[1];
        Assert.Equal(72.5m, r1.GetProperty("structuredScore").GetDecimal());
        Assert.Equal(JsonValueKind.Null, r1.GetProperty("semanticScore").ValueKind);
        Assert.Equal(2, r1.GetProperty("rank").GetInt32());
        Assert.Equal("Half Match", r1.GetProperty("displayName").GetString());
        Assert.Equal("Partial", r1.GetProperty("availability").GetString());
        Assert.Equal(0.5m, r1.GetProperty("experienceFactor").GetDecimal());
        Assert.Equal(["Java"], r1.GetProperty("matchedRequired").EnumerateArray().Select(s => s.GetProperty("name").GetString()));
        Assert.Equal(["Spring Boot"], r1.GetProperty("matchedPreferred").EnumerateArray().Select(s => s.GetProperty("name").GetString()));
        Assert.Equal(["Apache Kafka"], r1.GetProperty("missingPreferred").EnumerateArray().Select(s => s.GetProperty("name").GetString()));
        var contributions = r1.GetProperty("components").GetProperty("contributions");
        Assert.Equal(45m, contributions.GetProperty("required").GetDecimal());
        Assert.Equal(20m, contributions.GetProperty("preferred").GetDecimal());
        Assert.Equal(7.5m, contributions.GetProperty("experience").GetDecimal());
        Assert.Equal(1, r1.GetProperty("tieSize").GetInt32());
        Assert.Contains("Confirmed required skills: Java (1 of 1).", r1.GetProperty("explanation").GetString(), StringComparison.Ordinal);
        Assert.Contains("not a probability", r1.GetProperty("explanation").GetString(), StringComparison.Ordinal);
        Assert.NotEmpty(r1.GetProperty("limitations").EnumerateArray());
        var evidence = r1.GetProperty("evidence").EnumerateArray().ToList();
        Assert.Equal(["Java", "Spring Boot"], evidence.Select(e => e.GetProperty("name").GetString()));
        Assert.Equal(["Required", "Preferred"], evidence.Select(e => e.GetProperty("kind").GetString()));
        Assert.All(evidence, e => Assert.Equal("manual", e.GetProperty("source").GetString()));
    }

    [Fact]
    public async Task Top_k_truncates_results_while_counts_and_tie_size_cover_the_whole_pool_deterministically()
    {
        var ct = TestContext.Current.CancellationToken;
        await ResetDomainTablesAsync(database, ct);
        await using var factory = CreateFactory(database);
        using var client = factory.CreateClient();
        var java = await CreateSkillAsync(client, "Java", ct);
        var ids = new List<Guid>();
        for (var i = 0; i < 7; i++)
        {
            ids.Add(await PostIdAsync(client, "/api/employees", Employee($"Tied {i}", [java], 4m), ct));
        }

        var project = await PostIdAsync(client, "/api/projects", Project([java], []), ct);
        using var first = await MatchAsync(client, new { projectId = project, strategy = "baseline", topK = 3 }, ct);
        using var second = await MatchAsync(client, new { projectId = project, strategy = "baseline", topK = 3 }, ct);
        var a = await ReadJsonAsync(first, ct);
        var b = await ReadJsonAsync(second, ct);

        Assert.Equal(7, a.GetProperty("eligibleCount").GetInt32());
        var results = a.GetProperty("results").EnumerateArray().ToList();
        Assert.Equal(3, results.Count);
        Assert.All(results, r => Assert.Equal(7, r.GetProperty("tieSize").GetInt32()));
        var expected = ids.Select(id => id.ToString("D").ToLowerInvariant()).Order(StringComparer.Ordinal).Take(3).ToList();
        Assert.Equal(expected, results.Select(r => r.GetProperty("employeeId").GetString()));
        Assert.Equal([1, 2, 3], results.Select(r => r.GetProperty("rank").GetInt32()));
        Assert.Equal(a.GetProperty("results").GetRawText(), b.GetProperty("results").GetRawText());
    }

    [Fact]
    public async Task Project_without_eligible_candidates_returns_an_empty_ok_response()
    {
        var ct = TestContext.Current.CancellationToken;
        await ResetDomainTablesAsync(database, ct);
        await using var factory = CreateFactory(database);
        using var client = factory.CreateClient();
        var rust = await CreateSkillAsync(client, "Rust", ct);
        await PostIdAsync(client, "/api/employees", Employee("Near Miss", [rust], 6m), ct);
        await PostIdAsync(client, "/api/employees", Employee("Unknown Years", [rust], null), ct);
        var project = await PostIdAsync(client, "/api/projects", Project([rust], [], minimumYears: 8m, availabilityRequired: true), ct);

        using var response = await MatchAsync(client, new { projectId = project, strategy = "baseline" }, ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadJsonAsync(response, ct);
        Assert.Equal("noEligibleCandidates", body.GetProperty("status").GetString());
        Assert.Equal(0, body.GetProperty("eligibleCount").GetInt32());
        Assert.Equal(2, body.GetProperty("excludedCount").GetInt32());
        Assert.Equal(1, body.GetProperty("excludedByGate").GetProperty("experienceBelowMinimum").GetInt32());
        Assert.Equal(1, body.GetProperty("excludedByGate").GetProperty("experienceUnknown").GetInt32());
        Assert.Equal(8m, body.GetProperty("config").GetProperty("targetYears").GetDecimal());
        Assert.Empty(body.GetProperty("results").EnumerateArray());
        Assert.NotEmpty(body.GetProperty("warnings").EnumerateArray());
    }

    [Fact]
    public async Task Request_validation_unknown_and_archived_projects_and_unimplemented_strategies()
    {
        var ct = TestContext.Current.CancellationToken;
        await ResetDomainTablesAsync(database, ct);
        await using var factory = CreateFactory(database);
        using var client = factory.CreateClient();
        var java = await CreateSkillAsync(client, "Java", ct);
        var project = await PostIdAsync(client, "/api/projects", Project([java], []), ct);

        foreach (var (body, field) in new (object Body, string Field)[]
                 {
                     (new { projectId = project, strategy = "baseline", topK = 0 }, "topK"),
                     (new { projectId = project, strategy = "baseline", topK = 21 }, "topK"),
                     (new { projectId = project, strategy = "magic" }, "strategy"),
                     (new { projectId = project }, "strategy"),
                     (new { strategy = "baseline" }, "projectId"),
                     (new { projectId = project, strategy = "baseline", structuredWeight = 0.6 }, "structuredWeight"),
                 })
        {
            using var r = await MatchAsync(client, body, ct);
            Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
            Assert.True((await ReadJsonAsync(r, ct)).GetProperty("errors").TryGetProperty(field, out _), field);
        }

        foreach (var strategy in new[] { "semantic", "hybrid", "compare" })
        {
            using var r = await MatchAsync(client, new { projectId = project, strategy }, ct);
            Assert.Equal(HttpStatusCode.NotImplemented, r.StatusCode);
            Assert.Equal("strategyNotImplemented", (await ReadJsonAsync(r, ct)).GetProperty("code").GetString());
        }

        using (var missing = await MatchAsync(client, new { projectId = Guid.NewGuid(), strategy = "baseline" }, ct))
        {
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);
        }

        (await client.DeleteAsync(new Uri($"/api/projects/{project}", UriKind.Relative), ct)).Dispose();
        using var archived = await MatchAsync(client, new { projectId = project, strategy = "baseline" }, ct);
        Assert.Equal(HttpStatusCode.Conflict, archived.StatusCode);
        Assert.Equal("projectArchived", (await ReadJsonAsync(archived, ct)).GetProperty("code").GetString());
    }

    [Theory]
    [InlineData("Draft")]
    [InlineData("Active")]
    [InlineData("Completed")]
    public async Task Every_non_archived_project_status_can_be_matched(string status)
    {
        // The selector lists all non-archived projects of any status; the API must accept the same set (D53).
        var ct = TestContext.Current.CancellationToken;
        await ResetDomainTablesAsync(database, ct);
        await using var factory = CreateFactory(database);
        using var client = factory.CreateClient();
        var java = await CreateSkillAsync(client, "Java", ct);
        await PostIdAsync(client, "/api/employees", Employee("Someone", [java], 5m), ct);
        var project = await PostIdAsync(client, "/api/projects", Project([java], [], status: status), ct);

        using var listed = await client.GetAsync(new Uri("/api/projects?pageSize=100", UriKind.Relative), ct);
        Assert.Contains(project, (await ReadJsonAsync(listed, ct)).GetProperty("items").EnumerateArray().Select(p => p.GetProperty("id").GetGuid()));
        using var r = await MatchAsync(client, new { projectId = project, strategy = "baseline" }, ct);
        Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        Assert.Equal(1, (await ReadJsonAsync(r, ct)).GetProperty("eligibleCount").GetInt32());
    }

    [Fact]
    public async Task Held_out_projects_are_blocked_at_the_backend_and_development_projects_are_allowed()
    {
        var ct = TestContext.Current.CancellationToken;
        await ResetDomainTablesAsync(database, ct);
        var splitDir = Directory.CreateTempSubdirectory("skillmatch-split-");
        try
        {
            await using var setup = CreateFactory(database);
            using var setupClient = setup.CreateClient();
            var java = await CreateSkillAsync(setupClient, "Java", ct);
            await PostIdAsync(setupClient, "/api/employees", Employee("Dev Person", [java], 5m), ct);
            var devProject = await PostIdAsync(setupClient, "/api/projects", Project([java], []), ct);
            var heldOut = await PostIdAsync(setupClient, "/api/projects", Project([java], []), ct);

            // Test-only split file: the fixture "heldOut" project is listed under test.
            var splitPath = Path.Combine(splitDir.FullName, "split.json");
            await File.WriteAllTextAsync(splitPath,
                $$"""{"datasetVersion":"fixture","dev":[{"key":"fixture-dev","id":"{{devProject}}"}],"test":[{"key":"fixture-test","id":"{{heldOut}}"}]}""", ct);
            await using var factory = setup.WithWebHostBuilder(b => b.UseSetting("Matching:SplitFile", splitPath));
            using var client = factory.CreateClient();

            using var blocked = await MatchAsync(client, new { projectId = heldOut, strategy = "baseline" }, ct);
            Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
            var problem = await ReadJsonAsync(blocked, ct);
            Assert.Equal("heldOutProjectLocked", problem.GetProperty("code").GetString());
            Assert.False(problem.TryGetProperty("results", out _));

            using var allowed = await MatchAsync(client, new { projectId = devProject, strategy = "baseline" }, ct);
            Assert.Equal(HttpStatusCode.OK, allowed.StatusCode);

            var options = await client.GetFromJsonAsync<JsonElement>("/api/matches/options", ct);
            var guard = options.GetProperty("heldOutGuard");
            Assert.True(guard.GetProperty("enabled").GetBoolean());
            Assert.Equal("valid", guard.GetProperty("status").GetString());
            Assert.Equal([heldOut], guard.GetProperty("lockedProjectIds").EnumerateArray().Select(e => e.GetGuid()));
            Assert.Equal(["baseline"], options.GetProperty("strategies").EnumerateArray()
                .Where(s => s.GetProperty("available").GetBoolean()).Select(s => s.GetProperty("name").GetString()));
        }
        finally
        {
            splitDir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task Invalid_guard_configuration_fails_closed_for_matching_only()
    {
        var ct = TestContext.Current.CancellationToken;
        await ResetDomainTablesAsync(database, ct);
        await using var setup = CreateFactory(database);
        using var setupClient = setup.CreateClient();
        var java = await CreateSkillAsync(setupClient, "Java", ct);
        var project = await PostIdAsync(setupClient, "/api/projects", Project([java], []), ct);

        await using var factory = setup.WithWebHostBuilder(b => b.UseSetting("Matching:SplitFile", "data/evaluation/v1/does-not-exist.json"));
        using var client = factory.CreateClient();
        using var refused = await MatchAsync(client, new { projectId = project, strategy = "baseline" }, ct);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, refused.StatusCode);
        Assert.Equal("heldOutGuardUnavailable", (await ReadJsonAsync(refused, ct)).GetProperty("code").GetString());

        var options = await client.GetFromJsonAsync<JsonElement>("/api/matches/options", ct);
        Assert.Equal("invalid", options.GetProperty("heldOutGuard").GetProperty("status").GetString());
        using var crud = await client.GetAsync(new Uri("/api/projects", UriKind.Relative), ct);
        Assert.Equal(HttpStatusCode.OK, crud.StatusCode);
    }

    [Fact]
    public async Task Default_configuration_loads_the_repository_split_from_any_working_directory()
    {
        // Reads split.json only; ranks nothing.
        await using var factory = CreateFactory(database);
        using var client = factory.CreateClient();
        var options = await client.GetFromJsonAsync<JsonElement>("/api/matches/options", TestContext.Current.CancellationToken);
        Assert.Equal("valid", options.GetProperty("heldOutGuard").GetProperty("status").GetString());
        Assert.Equal(10, options.GetProperty("heldOutGuard").GetProperty("lockedProjectIds").GetArrayLength());
    }

    [Fact]
    public async Task Baseline_matching_makes_zero_ollama_calls()
    {
        var ct = TestContext.Current.CancellationToken;
        await ResetDomainTablesAsync(database, ct);
        var ollama = new CountingFakeOllamaClient(); // TEST-ONLY fake that counts every call
        await using var factory = new HealthApiFactory(database.ConnectionString, ollama);
        using var client = factory.CreateClient();

        // Let the unrelated startup embedding verification finish, then snapshot the counters.
        await factory.WaitForStartupVerificationAsync(ct);
        var java = await CreateSkillAsync(client, "Java", ct);
        await PostIdAsync(client, "/api/employees", Employee("Someone", [java], 3m), ct);
        var project = await PostIdAsync(client, "/api/projects", Project([java], []), ct);
        var embedBefore = ollama.EmbedCalls;
        var tagsBefore = ollama.ListModelsCalls;

        // Only matching endpoints are called in this window (no health polling).
        for (var i = 0; i < 3; i++)
        {
            using var r = await MatchAsync(client, new { projectId = project, strategy = "baseline" }, ct);
            Assert.Equal(HttpStatusCode.OK, r.StatusCode);
        }

        (await client.GetAsync(new Uri("/api/matches/options", UriKind.Relative), ct)).Dispose();
        Assert.Equal(embedBefore, ollama.EmbedCalls);
        Assert.Equal(tagsBefore, ollama.ListModelsCalls);
    }
}
