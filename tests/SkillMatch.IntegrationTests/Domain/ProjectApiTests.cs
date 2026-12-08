using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SkillMatch.IntegrationTests.Infrastructure;
using static SkillMatch.IntegrationTests.Infrastructure.DomainTestSupport;

namespace SkillMatch.IntegrationTests.Domain;

[Collection(TestDatabaseDefinition.Name)]
public sealed class ProjectApiTests(TestDatabase database)
{
    private static object Body((Guid Id, string Kind)[] skills, string? start = "2027-01-01", string? end = "2027-06-30", object? minimumYears = null, string description = "Fictional project.", bool availabilityRequired = true) => new
    {
        name = "Ledger API",
        description,
        minimumYears,
        availabilityRequired,
        status = "Active",
        startDate = start,
        endDate = end,
        skills = skills.Select(s => new { skillId = s.Id, kind = s.Kind, notes = (string?)null }).ToArray(),
    };

    [Fact]
    public async Task Create_update_archive_with_required_and_preferred_skills()
    {
        var ct = TestContext.Current.CancellationToken;
        await ResetDomainTablesAsync(database, ct);
        await using var factory = CreateFactory(database);
        using var client = factory.CreateClient();
        var java = await CreateSkillAsync(client, "Java", ct);
        var kafka = await CreateSkillAsync(client, "Apache Kafka", ct, "Kafka");

        using var created = await client.PostAsJsonAsync("/api/projects", Body([(java, "Required"), (kafka, "Preferred")], minimumYears: 4m), ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var project = await ReadJsonAsync(created, ct);
        var id = project.GetProperty("id").GetGuid();
        Assert.True(project.GetProperty("availabilityRequired").GetBoolean());
        Assert.Equal(4m, project.GetProperty("minimumYears").GetDecimal());
        Assert.Equal("2027-01-01", project.GetProperty("startDate").GetString());

        // Move Kafka from Preferred to Required (still one row per skill).
        using var updated = await client.PutAsJsonAsync($"/api/projects/{id}", Body([(java, "Required"), (kafka, "Required")], minimumYears: null, availabilityRequired: false), ct);
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        await using (var db = database.CreateAppContext())
        {
            var rows = await db.ProjectSkills.Where(s => s.ProjectId == id).ToListAsync(ct);
            Assert.Equal(2, rows.Count);
            Assert.All(rows, r => Assert.Equal("Required", r.Kind));
            var stored = await db.Projects.SingleAsync(p => p.Id == id, ct);
            Assert.Null(stored.MinimumYears);
            Assert.False(stored.AvailabilityRequired);
        }

        var list = await ReadJsonAsync(await client.GetAsync(new Uri("/api/projects?status=Active", UriKind.Relative), ct), ct);
        var item = list.GetProperty("items")[0];
        Assert.Equal(["Apache Kafka", "Java"], item.GetProperty("requiredSkills").EnumerateArray().Select(x => x.GetString()).ToArray());
        Assert.Equal(0, (await ReadJsonAsync(await client.GetAsync(new Uri("/api/projects?status=Draft", UriKind.Relative), ct), ct)).GetProperty("total").GetInt32());

        Assert.Equal(HttpStatusCode.NoContent, (await client.DeleteAsync(new Uri($"/api/projects/{id}", UriKind.Relative), ct)).StatusCode);
        Assert.Equal(0, (await ReadJsonAsync(await client.GetAsync(new Uri("/api/projects", UriKind.Relative), ct), ct)).GetProperty("total").GetInt32());
        using var editArchived = await client.PutAsJsonAsync($"/api/projects/{id}", Body([(java, "Required")]), ct);
        Assert.Equal(HttpStatusCode.Conflict, editArchived.StatusCode);
    }

    [Fact]
    public async Task Skill_cannot_be_both_required_and_preferred_and_invalid_values_are_rejected()
    {
        var ct = TestContext.Current.CancellationToken;
        await ResetDomainTablesAsync(database, ct);
        await using var factory = CreateFactory(database);
        using var client = factory.CreateClient();
        var java = await CreateSkillAsync(client, "Java", ct);

        async Task<JsonElement> Errors(object body)
        {
            using var r = await client.PostAsJsonAsync("/api/projects", body, ct);
            Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
            return (await ReadJsonAsync(r, ct)).GetProperty("errors");
        }

        Assert.True((await Errors(Body([(java, "Required"), (java, "Preferred")]))).TryGetProperty("skills[1].skillId", out _));
        Assert.True((await Errors(Body([(java, "Required")], start: "2027-06-01", end: "2027-05-31"))).TryGetProperty("endDate", out _));
        Assert.True((await Errors(Body([(java, "Required")], minimumYears: -1m))).TryGetProperty("minimumYears", out _));
        Assert.True((await Errors(Body([(java, "Mandatory")]))).TryGetProperty("skills[0].kind", out _));
        Assert.True((await Errors(Body([(Guid.NewGuid(), "Required")]))).TryGetProperty("skills[0].skillId", out _));
        Assert.True((await Errors(Body([(java, "Required")], description: new string('d', 4001)))).TryGetProperty("description", out _));

        await using var db = database.CreateAppContext();
        Assert.Equal(0, await db.Projects.CountAsync(ct));
    }

    [Fact]
    public async Task Project_without_required_skills_and_with_zero_minimum_is_valid()
    {
        var ct = TestContext.Current.CancellationToken;
        await ResetDomainTablesAsync(database, ct);
        await using var factory = CreateFactory(database);
        using var client = factory.CreateClient();
        using var r = await client.PostAsJsonAsync("/api/projects", Body([], start: null, end: null, minimumYears: 0m), ct);
        Assert.Equal(HttpStatusCode.Created, r.StatusCode);
    }

    [Fact]
    public async Task Malformed_json_returns_400_without_exception_details()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = CreateFactory(database);
        // Development defaults ThrowOnBadRequest to true (→ 500); the app disables it for every environment.
        // Asserted via options so the test host never runs as Development (which would load dev user-secrets).
        Assert.False(factory.Services.GetRequiredService<Microsoft.Extensions.Options.IOptions<Microsoft.AspNetCore.Routing.RouteHandlerOptions>>().Value.ThrowOnBadRequest);
        using var client = factory.CreateClient();
        using var content = new StringContent("{ not json", System.Text.Encoding.UTF8, "application/json");
        using var r = await client.PostAsync(new Uri("/api/projects", UriKind.Relative), content, ct);
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        var text = await r.Content.ReadAsStringAsync(ct);
        Assert.DoesNotContain("   at ", text, StringComparison.Ordinal);
    }
}
