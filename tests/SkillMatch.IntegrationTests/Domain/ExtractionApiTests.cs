using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using SkillMatch.Infrastructure.Extraction;
using SkillMatch.IntegrationTests.Health;
using SkillMatch.IntegrationTests.Infrastructure;
using static SkillMatch.IntegrationTests.Infrastructure.DomainTestSupport;

namespace SkillMatch.IntegrationTests.Domain;

/// <summary>
/// SM-05 extraction endpoint against the guarded <c>skillmatch_test</c> database with a TEST-ONLY generative provider.
/// No Anthropic call is made. Independent synthetic fixtures only (never canonical employees, projects or held-out text).
/// </summary>
[Collection(TestDatabaseDefinition.Name)]
public sealed class ExtractionApiTests(TestDatabase database)
{
    private const string PlaceholderKey = "test-placeholder-key-not-real";

    private static WebApplicationFactory<Program> Configured(WebApplicationFactory<Program> factory, FakeGenerativeAiProvider fake, params (string Key, string Value)[] settings) =>
        factory.WithWebHostBuilder(b =>
        {
            b.UseSetting("Anthropic:ApiKey", PlaceholderKey);
            foreach (var (key, value) in settings)
            {
                b.UseSetting(key, value);
            }

            b.ConfigureTestServices(s =>
            {
                s.RemoveAll<IGenerativeAiProvider>();
                s.AddSingleton<IGenerativeAiProvider>(fake);
            });
        });

    private static Task<HttpResponseMessage> ExtractAsync(HttpClient client, object body, CancellationToken ct) =>
        client.PostAsJsonAsync("/api/ai/extract-skills", body, ct);

    private static async Task<(int Skills, int Aliases, int Employees, int Projects, int EmployeeSkills, int ProjectSkills)> CountsAsync(TestDatabase database, CancellationToken ct)
    {
        await using var db = database.CreateAppContext();
        return (await db.Skills.CountAsync(ct), await db.SkillAliases.CountAsync(ct), await db.Employees.CountAsync(ct),
            await db.Projects.CountAsync(ct), await db.EmployeeSkills.CountAsync(ct), await db.ProjectSkills.CountAsync(ct));
    }

    [Fact]
    public async Task Unconfigured_extraction_is_unavailable_and_health_makes_no_provider_call()
    {
        var ct = TestContext.Current.CancellationToken;
        var fake = new FakeGenerativeAiProvider();
        await using var baseFactory = CreateFactory(database);
        await using var factory = baseFactory.WithWebHostBuilder(b => b.ConfigureTestServices(s =>
        {
            s.RemoveAll<IGenerativeAiProvider>();
            s.AddSingleton<IGenerativeAiProvider>(fake);
        }));
        using var client = factory.CreateClient();

        using var response = await ExtractAsync(client, new { type = "employee", text = "Built Java services." }, ct);
        Assert.Equal(HttpStatusCode.ServiceUnavailable, response.StatusCode);
        Assert.Equal("extractionUnavailable", (await ReadJsonAsync(response, ct)).GetProperty("code").GetString());

        var status = await client.GetFromJsonAsync<JsonElement>("/api/ai/status", ct);
        Assert.False(status.GetProperty("configured").GetBoolean());
        Assert.Equal("claude-haiku-5-5", status.GetProperty("model").GetString());
        Assert.Contains("synthetic data only", status.GetProperty("notice").GetString(), StringComparison.OrdinalIgnoreCase);

        using var health = await client.GetAsync(new Uri("/api/health", UriKind.Relative), ct);
        Assert.Equal(0, fake.Calls);
    }

    [Fact]
    public async Task Configured_health_and_status_make_no_provider_call_and_never_return_the_key()
    {
        var ct = TestContext.Current.CancellationToken;
        var fake = new FakeGenerativeAiProvider();
        await using var baseFactory = CreateFactory(database);
        await using var factory = Configured(baseFactory, fake);
        using var client = factory.CreateClient();
        for (var i = 0; i < 3; i++)
        {
            using var health = await client.GetAsync(new Uri("/api/health", UriKind.Relative), ct);
            var text = await health.Content.ReadAsStringAsync(ct);
            Assert.DoesNotContain(PlaceholderKey, text, StringComparison.Ordinal);
            Assert.True(JsonDocument.Parse(text).RootElement.GetProperty("claude").GetProperty("configured").GetBoolean());
        }

        var status = await client.GetStringAsync(new Uri("/api/ai/status", UriKind.Relative), ct);
        Assert.DoesNotContain(PlaceholderKey, status, StringComparison.Ordinal);
        Assert.Equal(0, fake.Calls);
    }

    [Theory]
    [InlineData(null, "Built Java.", "type")]
    [InlineData("manager", "Built Java.", "type")]
    [InlineData("employee", "   ", "text")]
    [InlineData("employee", null, "text")]
    public async Task Invalid_requests_are_rejected_without_a_provider_call(string? type, string? text, string field)
    {
        var ct = TestContext.Current.CancellationToken;
        var fake = new FakeGenerativeAiProvider();
        await using var baseFactory = CreateFactory(database);
        await using var factory = Configured(baseFactory, fake);
        using var client = factory.CreateClient();
        using var response = await ExtractAsync(client, new { type, text }, ct);
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.True((await ReadJsonAsync(response, ct)).GetProperty("errors").TryGetProperty(field, out _));
        Assert.Equal(0, fake.Calls);
    }

    [Fact]
    public async Task Over_limit_text_and_employee_project_id_are_rejected_never_truncated()
    {
        var ct = TestContext.Current.CancellationToken;
        var fake = new FakeGenerativeAiProvider();
        await using var baseFactory = CreateFactory(database);
        await using var factory = Configured(baseFactory, fake);
        using var client = factory.CreateClient();
        using var tooLong = await ExtractAsync(client, new { type = "employee", text = new string('x', 4001) }, ct);
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
        using var withId = await ExtractAsync(client, new { type = "employee", text = "Built Java.", projectId = Guid.NewGuid() }, ct);
        Assert.Equal(HttpStatusCode.BadRequest, withId.StatusCode);
        using var atLimit = await ExtractAsync(client, new { type = "employee", text = new string('x', 4000) }, ct);
        Assert.Equal(HttpStatusCode.OK, atLimit.StatusCode);
        Assert.Equal(1, fake.Calls);
        Assert.Equal(4000, Assert.Single(fake.Received).Text.Length);
    }

    [Fact]
    public async Task Extraction_resolves_exact_alias_and_unknown_skills_and_writes_nothing()
    {
        var ct = TestContext.Current.CancellationToken;
        await ResetDomainTablesAsync(database, ct);
        var fake = new FakeGenerativeAiProvider();
        await using var baseFactory = CreateFactory(database);
        await using var factory = Configured(baseFactory, fake);
        using var client = factory.CreateClient();
        var java = await CreateSkillAsync(client, "Java", ct, "Java SE");
        var kubernetes = await CreateSkillAsync(client, "Kubernetes", ct, "K8s");
        var terraformCloud = await CreateSkillAsync(client, "Terraform Cloud", ct);
        await CreateSkillAsync(client, "JavaScript", ct, "JS");

        const string source = "Synthetic fixture: built Java services.\nRan workloads on K8s clusters. Wrote Terraform modules. No experience with Ansible.";
        fake.Script = (_, _) => FakeGenerativeAiProvider.Success("""
            {"suggestions":[
              {"name":"Java","excerpt":"built Java  services.","kind":"not_applicable"},
              {"name":"K8s","excerpt":"Ran workloads on K8s clusters.","kind":"not_applicable"},
              {"name":"Terraform","excerpt":"Wrote Terraform modules.","kind":"not_applicable"},
              {"name":"Ansible","excerpt":"No experience with Ansible.","kind":"not_applicable"},
              {"name":"Docker","excerpt":"Ran Docker images.","kind":"not_applicable"}
            ]}
            """);
        var before = await CountsAsync(database, ct);

        using var response = await ExtractAsync(client, new { type = "employee", text = source }, ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadJsonAsync(response, ct);

        Assert.Equal(before, await CountsAsync(database, ct)); // nothing persisted, no skill or alias created
        Assert.Equal(("employee", source), Assert.Single(fake.Received)); // only the mode and the text
        Assert.Equal("anthropic", body.GetProperty("provider").GetString());
        Assert.Equal("claude-haiku-5-5", body.GetProperty("model").GetString());
        Assert.Equal("extract-v1", body.GetProperty("promptVersion").GetString());
        Assert.Equal(SkillExtractionService.SourceHash(source), body.GetProperty("sourceHash").GetString());
        Assert.Equal(1500, body.GetProperty("usage").GetProperty("inputTokens").GetInt64());
        Assert.Equal("estimated", body.GetProperty("cost").GetProperty("status").GetString());
        Assert.Equal(0.00035m, body.GetProperty("cost").GetProperty("estimatedUsd").GetDecimal()); // 1500 × 0.10/M + 400 × 0.50/M

        var suggestions = body.GetProperty("suggestions").EnumerateArray().ToList();
        Assert.Equal(3, suggestions.Count);
        Assert.Equal("exact", suggestions[0].GetProperty("match").GetString());
        Assert.Equal(java, suggestions[0].GetProperty("canonicalSkillId").GetGuid());
        Assert.Equal("built Java services.", suggestions[0].GetProperty("evidence").GetString());
        Assert.Equal(JsonValueKind.Null, suggestions[0].GetProperty("kind").ValueKind);
        Assert.Equal("alias", suggestions[1].GetProperty("match").GetString());
        Assert.Equal(kubernetes, suggestions[1].GetProperty("canonicalSkillId").GetGuid());
        Assert.Equal(["K8s"], suggestions[1].GetProperty("canonicalAliases").EnumerateArray().Select(a => a.GetString()));
        Assert.Equal("unknown", suggestions[2].GetProperty("match").GetString());
        Assert.Equal(JsonValueKind.Null, suggestions[2].GetProperty("canonicalSkillId").ValueKind);
        Assert.Equal([terraformCloud], suggestions[2].GetProperty("possibleMatches").EnumerateArray().Select(p => p.GetProperty("id").GetGuid()));
        Assert.Equal(["negatedEvidence", "evidenceNotFound"], body.GetProperty("warnings").EnumerateArray().Select(w => w.GetProperty("code").GetString()));
    }

    [Fact]
    public async Task Project_extraction_returns_kinds_as_hints_only()
    {
        var ct = TestContext.Current.CancellationToken;
        await ResetDomainTablesAsync(database, ct);
        var fake = new FakeGenerativeAiProvider();
        await using var baseFactory = CreateFactory(database);
        await using var factory = Configured(baseFactory, fake);
        using var client = factory.CreateClient();
        await CreateSkillAsync(client, "Java", ct);
        await CreateSkillAsync(client, "Apache Kafka", ct, "Kafka");
        const string source = "Fixture ledger project. Java is required. Kafka experience is a plus. Uses Grafana.";
        fake.Script = (_, _) => FakeGenerativeAiProvider.Success("""
            {"suggestions":[
              {"name":"Java","excerpt":"Java is required.","kind":"required"},
              {"name":"Kafka","excerpt":"Kafka experience is a plus.","kind":"Preferred"},
              {"name":"Grafana","excerpt":"Uses Grafana.","kind":"required"}
            ]}
            """);
        using var response = await ExtractAsync(client, new { type = "project", text = source }, ct);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var body = await ReadJsonAsync(response, ct);
        Assert.Equal(["required", "preferred", "unspecified"],
            body.GetProperty("suggestions").EnumerateArray().Select(s => s.GetProperty("kind").GetString()));
        Assert.Equal("kindNotSupported", Assert.Single(body.GetProperty("warnings").EnumerateArray()).GetProperty("code").GetString());
    }

    [Fact]
    public async Task Held_out_project_is_blocked_before_any_provider_call_and_invalid_guard_fails_closed()
    {
        var ct = TestContext.Current.CancellationToken;
        await ResetDomainTablesAsync(database, ct);
        var fake = new FakeGenerativeAiProvider();
        await using var setup = CreateFactory(database);
        using var setupClient = setup.CreateClient();
        var java = await CreateSkillAsync(setupClient, "Java", ct);
        var project = new
        {
            name = "Fixture Project",
            description = "Fixture ledger project. Java is required.",
            minimumYears = (decimal?)null,
            availabilityRequired = false,
            status = "Active",
            startDate = (string?)null,
            endDate = (string?)null,
            skills = new[] { new { skillId = java, kind = "Required", notes = (string?)null } },
        };
        using var created = await setupClient.PostAsJsonAsync("/api/projects", project, ct);
        var heldOut = (await ReadJsonAsync(created, ct)).GetProperty("id").GetGuid();
        var splitDir = Directory.CreateTempSubdirectory("skillmatch-split-");
        try
        {
            // Test-only split file: the fixture project is listed under test.
            var splitPath = Path.Combine(splitDir.FullName, "split.json");
            await File.WriteAllTextAsync(splitPath,
                $$"""{"datasetVersion":"fixture","dev":[{"key":"fixture-dev","id":"{{Guid.NewGuid()}}"}],"test":[{"key":"fixture-test","id":"{{heldOut}}"}]}""", ct);
            await using (var factory = Configured(setup, fake, ("Matching:SplitFile", splitPath)))
            {
                using var client = factory.CreateClient();
                using var blocked = await ExtractAsync(client, new { type = "project", text = "Java is required.", projectId = heldOut }, ct);
                Assert.Equal(HttpStatusCode.Conflict, blocked.StatusCode);
                Assert.Equal("heldOutProjectLocked", (await ReadJsonAsync(blocked, ct)).GetProperty("code").GetString());
                Assert.Equal(0, fake.Calls);

                using var other = await ExtractAsync(client, new { type = "project", text = "Java is required.", projectId = Guid.NewGuid() }, ct);
                Assert.Equal(HttpStatusCode.OK, other.StatusCode);
                Assert.Equal(1, fake.Calls);
            }

            await using var invalid = Configured(setup, fake, ("Matching:SplitFile", "data/evaluation/v1/does-not-exist.json"));
            using var invalidClient = invalid.CreateClient();
            using var refused = await ExtractAsync(invalidClient, new { type = "project", text = "Java is required." }, ct);
            Assert.Equal(HttpStatusCode.ServiceUnavailable, refused.StatusCode);
            Assert.Equal("heldOutGuardUnavailable", (await ReadJsonAsync(refused, ct)).GetProperty("code").GetString());
            Assert.Equal(1, fake.Calls);
            using var employee = await ExtractAsync(invalidClient, new { type = "employee", text = "Built Java services." }, ct);
            Assert.Equal(HttpStatusCode.OK, employee.StatusCode); // employee extraction does not involve projects
        }
        finally
        {
            splitDir.Delete(recursive: true);
        }
    }

    [Fact]
    public async Task A_second_concurrent_extraction_is_refused_as_busy()
    {
        var ct = TestContext.Current.CancellationToken;
        var release = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var fake = new FakeGenerativeAiProvider { Block = release.Task };
        await using var baseFactory = CreateFactory(database);
        await using var factory = Configured(baseFactory, fake);
        using var client = factory.CreateClient();

        var first = ExtractAsync(client, new { type = "employee", text = "Built Java services." }, ct);
        while (fake.Calls == 0)
        {
            await Task.Delay(10, ct);
        }

        using var second = await ExtractAsync(client, new { type = "employee", text = "Built Java services." }, ct);
        Assert.Equal((HttpStatusCode)429, second.StatusCode);
        Assert.Equal("extractionBusy", (await ReadJsonAsync(second, ct)).GetProperty("code").GetString());
        release.SetResult();
        using var firstResponse = await first;
        Assert.Equal(HttpStatusCode.OK, firstResponse.StatusCode);
        Assert.Equal(1, fake.Calls);
    }

    [Fact]
    public async Task Failed_attempts_count_toward_the_hourly_cap_and_are_never_retried()
    {
        var ct = TestContext.Current.CancellationToken;
        var fake = new FakeGenerativeAiProvider { Script = (_, _) => FakeGenerativeAiProvider.Failure(ProviderFailures.Unavailable) };
        await using var baseFactory = CreateFactory(database);
        await using var factory = Configured(baseFactory, fake, ("Anthropic:MaxAttemptsPerHour", "2"));
        using var client = factory.CreateClient();

        for (var i = 1; i <= 2; i++)
        {
            using var failed = await ExtractAsync(client, new { type = "employee", text = "Built Java services." }, ct);
            Assert.Equal(HttpStatusCode.BadGateway, failed.StatusCode);
            var problem = await ReadJsonAsync(failed, ct);
            Assert.Equal("providerUnavailable", problem.GetProperty("code").GetString());
            Assert.Equal("unknown", problem.GetProperty("cost").GetProperty("status").GetString()); // never reported as zero
            Assert.Equal(i, fake.Calls); // exactly one attempt per request
        }

        using var capped = await ExtractAsync(client, new { type = "employee", text = "Built Java services." }, ct);
        Assert.Equal((HttpStatusCode)429, capped.StatusCode);
        var cappedBody = await ReadJsonAsync(capped, ct);
        Assert.Equal("extractionRateCapped", cappedBody.GetProperty("code").GetString());
        Assert.True(cappedBody.GetProperty("retryAfterSeconds").GetInt32() > 0);
        Assert.Equal(2, fake.Calls);
        Assert.Equal(2, (await client.GetFromJsonAsync<JsonElement>("/api/ai/status", ct)).GetProperty("attemptsInLastHour").GetInt32());
    }

    [Fact]
    public async Task The_overall_deadline_returns_a_timeout_with_unknown_cost_and_releases_the_gate()
    {
        var ct = TestContext.Current.CancellationToken;
        var never = new TaskCompletionSource();
        var fake = new FakeGenerativeAiProvider { Block = never.Task };
        await using var baseFactory = CreateFactory(database);
        await using var factory = Configured(baseFactory, fake, ("Anthropic:DeadlineSeconds", "1"));
        using var client = factory.CreateClient();
        using var timedOut = await ExtractAsync(client, new { type = "employee", text = "Built Java services." }, ct);
        Assert.Equal(HttpStatusCode.GatewayTimeout, timedOut.StatusCode);
        var problem = await ReadJsonAsync(timedOut, ct);
        Assert.Equal("providerTimeout", problem.GetProperty("code").GetString());
        Assert.Equal("unknown", problem.GetProperty("cost").GetProperty("status").GetString());

        fake.Block = null; // the in-flight slot was released: the next request runs
        using var next = await ExtractAsync(client, new { type = "employee", text = "Built Java services." }, ct);
        Assert.Equal(HttpStatusCode.OK, next.StatusCode);
        Assert.Equal(2, fake.Calls);
    }

    [Theory]
    [InlineData(ProviderFailures.ModelRefused, 502)]
    [InlineData(ProviderFailures.OutputTruncated, 502)]
    [InlineData(ProviderFailures.AuthFailed, 502)]
    [InlineData(ProviderFailures.RateLimited, 503)]
    [InlineData(ProviderFailures.Timeout, 504)]
    public async Task Provider_failures_are_sanitized_and_keep_known_usage(string category, int status)
    {
        var ct = TestContext.Current.CancellationToken;
        var usage = category is ProviderFailures.ModelRefused or ProviderFailures.OutputTruncated ? new ProviderUsage(900, 4096, 0, 0) : null;
        var fake = new FakeGenerativeAiProvider { Script = (_, _) => FakeGenerativeAiProvider.Failure(category, usage, usage is null ? null : FakeGenerativeAiProvider.Model, 9) };
        await using var baseFactory = CreateFactory(database);
        await using var factory = Configured(baseFactory, fake);
        using var client = factory.CreateClient();
        using var response = await ExtractAsync(client, new { type = "employee", text = "Built Java services." }, ct);
        Assert.Equal((HttpStatusCode)status, response.StatusCode);
        var problem = await ReadJsonAsync(response, ct);
        Assert.Equal(category, problem.GetProperty("code").GetString());
        Assert.Equal(usage is null ? "unknown" : "estimated", problem.GetProperty("cost").GetProperty("status").GetString());
        Assert.Equal(usage is not null, problem.TryGetProperty("usage", out _));
        Assert.Equal(1, fake.Calls);
    }

    [Fact]
    public async Task Malformed_output_and_model_mismatch_are_discarded_without_echoing_model_text()
    {
        var ct = TestContext.Current.CancellationToken;
        var fake = new FakeGenerativeAiProvider { Script = (_, _) => FakeGenerativeAiProvider.Success("""{"suggestions":[{"name":"RAW-MODEL-TEXT","excerpt":"x","kind":"required","extra":true}]}""") };
        await using var baseFactory = CreateFactory(database);
        await using var factory = Configured(baseFactory, fake);
        using var client = factory.CreateClient();
        using var malformed = await ExtractAsync(client, new { type = "employee", text = "Built Java services." }, ct);
        Assert.Equal(HttpStatusCode.BadGateway, malformed.StatusCode);
        var text = await malformed.Content.ReadAsStringAsync(ct);
        Assert.Contains("invalidModelOutput", text, StringComparison.Ordinal);
        Assert.DoesNotContain("RAW-MODEL-TEXT", text, StringComparison.Ordinal);

        fake.Script = (_, _) => FakeGenerativeAiProvider.Failure(ProviderFailures.ModelMismatch, new ProviderUsage(900, 300, 0, 0), "claude-sonnet-5-5");
        using var mismatch = await ExtractAsync(client, new { type = "employee", text = "Built Java services." }, ct);
        var problem = await ReadJsonAsync(mismatch, ct);
        Assert.Equal("modelMismatch", problem.GetProperty("code").GetString());
        Assert.Equal("unavailable", problem.GetProperty("cost").GetProperty("status").GetString()); // Haiku rates never applied to another model
    }

    [Fact]
    public async Task Direct_api_requests_cannot_bypass_ai_confirmed_evidence_requirements()
    {
        var ct = TestContext.Current.CancellationToken;
        await ResetDomainTablesAsync(database, ct);
        await using var factory = CreateFactory(database);
        using var client = factory.CreateClient();
        var java = await CreateSkillAsync(client, "Java", ct);
        var kubernetes = await CreateSkillAsync(client, "Kubernetes", ct, "K8s");
        const string experience = "Synthetic fixture: built Java  services.\nRan workloads on K8s clusters.";
        object Employee(string text, params (Guid Skill, string? Evidence, string Source)[] skills) => new
        {
            displayName = "Fixture Person",
            title = "Engineer",
            department = (string?)null,
            summary = "Fixture.",
            experienceText = text,
            totalYears = (decimal?)null,
            availability = "Available",
            skills = skills.Select(x => new { skillId = x.Skill, proficiency = (int?)null, years = (decimal?)null, evidence = x.Evidence, source = x.Source }).ToArray(),
            certifications = Array.Empty<object>(),
        };

        async Task AssertEvidenceRejectedAsync(HttpResponseMessage response, string field = "skills[0].evidence")
        {
            Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
            Assert.True((await ReadJsonAsync(response, ct)).GetProperty("errors").TryGetProperty(field, out _), field);
        }

        var before = await CountsAsync(database, ct);
        using (var missing = await client.PostAsJsonAsync("/api/employees", Employee(experience, (java, null, "ai_confirmed")), ct))
        {
            await AssertEvidenceRejectedAsync(missing);
        }

        using (var notInText = await client.PostAsJsonAsync("/api/employees", Employee(experience, (java, "Built Java services for ten years.", "ai_confirmed")), ct))
        {
            await AssertEvidenceRejectedAsync(notInText);
        }

        using (var wrongCase = await client.PostAsJsonAsync("/api/employees", Employee(experience, (java, "BUILT JAVA SERVICES.", "ai_confirmed")), ct))
        {
            await AssertEvidenceRejectedAsync(wrongCase);
        }

        // In the text, but it does not name the selected skill (Kubernetes evidence attached to Java).
        using (var wrongSkill = await client.PostAsJsonAsync("/api/employees", Employee(experience, (java, "Ran workloads on K8s clusters.", "ai_confirmed")), ct))
        {
            await AssertEvidenceRejectedAsync(wrongSkill);
        }

        Assert.Equal(before, await CountsAsync(database, ct)); // nothing was written by the rejected requests

        // Valid: whitespace-normalized excerpt naming the skill, and an alias naming Kubernetes.
        using var saved = await client.PostAsJsonAsync("/api/employees",
            Employee(experience, (java, "built Java services.", "ai_confirmed"), (kubernetes, "Ran workloads on K8s clusters.", "ai_confirmed")), ct);
        Assert.Equal(HttpStatusCode.Created, saved.StatusCode);
        var id = (await ReadJsonAsync(saved, ct)).GetProperty("id").GetGuid();

        // A previously saved AI-confirmed skill: editing the experience text so the evidence disappears is rejected.
        const string edited = "Synthetic fixture: built Java services.";
        using (var stale = await client.PutAsJsonAsync($"/api/employees/{id}",
            Employee(edited, (java, "built Java services.", "ai_confirmed"), (kubernetes, "Ran workloads on K8s clusters.", "ai_confirmed")), ct))
        {
            await AssertEvidenceRejectedAsync(stale, "skills[1].evidence");
        }

        // Re-sending it unchanged as "reconfirmed" does not help; converting to manual with the evidence cleared does.
        using var manual = await client.PutAsJsonAsync($"/api/employees/{id}",
            Employee(edited, (java, "built Java services.", "ai_confirmed"), (kubernetes, null, "manual")), ct);
        Assert.Equal(HttpStatusCode.OK, manual.StatusCode);
        var skills = (await ReadJsonAsync(manual, ct)).GetProperty("skills").EnumerateArray()
            .ToDictionary(e => e.GetProperty("skillId").GetGuid(), e => (Source: e.GetProperty("source").GetString(), Evidence: e.GetProperty("evidence").GetString()));
        Assert.Equal(("ai_confirmed", "built Java services."), skills[java]);
        Assert.Equal(("manual", (string?)null), skills[kubernetes]);
    }
}
