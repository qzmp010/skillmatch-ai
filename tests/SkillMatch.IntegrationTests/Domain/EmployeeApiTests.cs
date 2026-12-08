using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SkillMatch.IntegrationTests.Infrastructure;
using static SkillMatch.IntegrationTests.Infrastructure.DomainTestSupport;

namespace SkillMatch.IntegrationTests.Domain;

[Collection(TestDatabaseDefinition.Name)]
public sealed class EmployeeApiTests(TestDatabase database)
{
    private static object Body(Guid[] skills, string summary = "Builds services.", object? totalYears = null, string availability = "Available", string displayName = "Test Person") => new
    {
        displayName,
        title = "Backend Engineer",
        department = "Platform",
        summary,
        experienceText = "Fictional experience text.",
        totalYears = totalYears ?? 5.5m,
        availability,
        skills = skills.Select((id, i) => new { skillId = id, proficiency = i == 0 ? 3 : (int?)null, years = i == 0 ? 2.5m : (decimal?)null, evidence = (string?)null, source = "manual" }).ToArray(),
        certifications = new[] { new { name = "Synthetic Cert", issuer = "Issuer", year = 2024 } },
    };

    [Fact]
    public async Task Create_read_update_list_and_archive_persist_to_the_database()
    {
        var ct = TestContext.Current.CancellationToken;
        await ResetDomainTablesAsync(database, ct);
        await using var factory = CreateFactory(database);
        using var client = factory.CreateClient();
        var java = await CreateSkillAsync(client, "Java", ct);
        var sql = await CreateSkillAsync(client, "SQL", ct);

        using var created = await client.PostAsJsonAsync("/api/employees", Body([java, sql]), ct);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var employee = await ReadJsonAsync(created, ct);
        var id = employee.GetProperty("id").GetGuid();
        Assert.Equal($"/api/employees/{id}", created.Headers.Location?.ToString());
        Assert.Equal(2, employee.GetProperty("skills").GetArrayLength());
        Assert.Equal(5.5m, employee.GetProperty("totalYears").GetDecimal());

        // Persistence re-read through a fresh context.
        await using (var db = database.CreateAppContext())
        {
            var row = await db.Employees.Include(e => e.Skills).Include(e => e.Certifications).SingleAsync(e => e.Id == id, ct);
            Assert.Equal("Test Person", row.DisplayName);
            Assert.Equal(2, row.Skills.Count);
            Assert.Single(row.Certifications);
            Assert.Equal(TimeSpan.Zero, row.CreatedAt.Offset);
        }

        var createdAt = employee.GetProperty("createdAt").GetDateTimeOffset();
        await Task.Delay(20, ct);
        using var updated = await client.PutAsJsonAsync($"/api/employees/{id}", Body([sql], summary: "Updated summary", totalYears: 7m), ct);
        Assert.Equal(HttpStatusCode.OK, updated.StatusCode);
        var after = await ReadJsonAsync(updated, ct);
        Assert.Equal("Updated summary", after.GetProperty("summary").GetString());
        Assert.Single(after.GetProperty("skills").EnumerateArray());
        Assert.Equal(createdAt, after.GetProperty("createdAt").GetDateTimeOffset());
        Assert.True(after.GetProperty("updatedAt").GetDateTimeOffset() > createdAt);

        using var list = await client.GetAsync(new Uri("/api/employees", UriKind.Relative), ct);
        var page = await ReadJsonAsync(list, ct);
        Assert.Equal(1, page.GetProperty("total").GetInt32());
        Assert.Equal(1, page.GetProperty("page").GetInt32());

        using var archived = await client.DeleteAsync(new Uri($"/api/employees/{id}", UriKind.Relative), ct);
        Assert.Equal(HttpStatusCode.NoContent, archived.StatusCode);
        using var archivedAgain = await client.DeleteAsync(new Uri($"/api/employees/{id}", UriKind.Relative), ct);
        Assert.Equal(HttpStatusCode.NoContent, archivedAgain.StatusCode);

        var listAfter = await ReadJsonAsync(await client.GetAsync(new Uri("/api/employees", UriKind.Relative), ct), ct);
        Assert.Equal(0, listAfter.GetProperty("total").GetInt32());
        var withArchived = await ReadJsonAsync(await client.GetAsync(new Uri("/api/employees?includeArchived=true", UriKind.Relative), ct), ct);
        Assert.Equal(1, withArchived.GetProperty("total").GetInt32());

        // Archived record still readable, not editable, and still in the database (not hard-deleted).
        var detail = await ReadJsonAsync(await client.GetAsync(new Uri($"/api/employees/{id}", UriKind.Relative), ct), ct);
        Assert.NotEqual(JsonValueKind.Null, detail.GetProperty("archivedAt").ValueKind);
        using var editArchived = await client.PutAsJsonAsync($"/api/employees/{id}", Body([sql]), ct);
        Assert.Equal(HttpStatusCode.Conflict, editArchived.StatusCode);
        await using (var db = database.CreateAppContext())
        {
            Assert.True(await db.Employees.AnyAsync(e => e.Id == id && e.ArchivedAt != null, ct));
        }
    }

    [Fact]
    public async Task Over_limit_text_is_rejected_with_400_and_nothing_is_truncated_or_saved()
    {
        var ct = TestContext.Current.CancellationToken;
        await ResetDomainTablesAsync(database, ct);
        await using var factory = CreateFactory(database);
        using var client = factory.CreateClient();
        var java = await CreateSkillAsync(client, "Java", ct);

        using var tooLong = await client.PostAsJsonAsync("/api/employees", Body([java], summary: new string('s', 1001)), ct);
        Assert.Equal(HttpStatusCode.BadRequest, tooLong.StatusCode);
        var problem = await ReadJsonAsync(tooLong, ct);
        Assert.Contains("1001", problem.GetProperty("errors").GetProperty("summary")[0].GetString(), StringComparison.Ordinal);

        using var ok = await client.PostAsJsonAsync("/api/employees", Body([java], summary: new string('s', 1000)), ct);
        Assert.Equal(HttpStatusCode.Created, ok.StatusCode);
        var id = (await ReadJsonAsync(ok, ct)).GetProperty("id").GetGuid();

        using var updateTooLong = await client.PutAsJsonAsync($"/api/employees/{id}", Body([java], summary: new string('x', 1001)), ct);
        Assert.Equal(HttpStatusCode.BadRequest, updateTooLong.StatusCode);
        await using var db = database.CreateAppContext();
        var stored = await db.Employees.SingleAsync(e => e.Id == id, ct);
        Assert.Equal(new string('s', 1000), stored.Summary);
        Assert.Equal(1, await db.Employees.CountAsync(ct));
    }

    [Fact]
    public async Task Invalid_years_availability_unknown_skill_and_duplicates_return_field_errors()
    {
        var ct = TestContext.Current.CancellationToken;
        await ResetDomainTablesAsync(database, ct);
        await using var factory = CreateFactory(database);
        using var client = factory.CreateClient();
        var java = await CreateSkillAsync(client, "Java", ct);

        async Task<JsonElement> Errors(object body)
        {
            using var r = await client.PostAsJsonAsync("/api/employees", body, ct);
            Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
            return (await ReadJsonAsync(r, ct)).GetProperty("errors");
        }

        Assert.True((await Errors(Body([java], totalYears: -1m))).TryGetProperty("totalYears", out _));
        Assert.True((await Errors(Body([java], totalYears: 61m))).TryGetProperty("totalYears", out _));
        Assert.True((await Errors(Body([java], availability: "Busy"))).TryGetProperty("availability", out _));
        Assert.True((await Errors(Body([java, Guid.NewGuid()]))).TryGetProperty("skills[1].skillId", out _));
        Assert.True((await Errors(Body([java, java]))).TryGetProperty("skills[1].skillId", out _));
        Assert.True((await Errors(Body([java], displayName: " "))).TryGetProperty("displayName", out _));

        await using var db = database.CreateAppContext();
        Assert.Equal(0, await db.Employees.CountAsync(ct));
    }

    [Fact]
    public async Task Unknown_ids_return_404_and_bad_paging_returns_400()
    {
        var ct = TestContext.Current.CancellationToken;
        await ResetDomainTablesAsync(database, ct);
        await using var factory = CreateFactory(database);
        using var client = factory.CreateClient();

        Assert.Equal(HttpStatusCode.NotFound, (await client.GetAsync(new Uri($"/api/employees/{Guid.NewGuid()}", UriKind.Relative), ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.DeleteAsync(new Uri($"/api/employees/{Guid.NewGuid()}", UriKind.Relative), ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(new Uri("/api/employees?pageSize=101", UriKind.Relative), ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(new Uri("/api/employees?page=0", UriKind.Relative), ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(new Uri("/api/employees?availability=Busy", UriKind.Relative), ct)).StatusCode);
    }

    [Fact]
    public async Task Search_uses_aliases_and_keeps_Java_and_JavaScript_distinct()
    {
        var ct = TestContext.Current.CancellationToken;
        await ResetDomainTablesAsync(database, ct);
        await using var factory = CreateFactory(database);
        using var client = factory.CreateClient();
        var java = await CreateSkillAsync(client, "Java", ct);
        var js = await CreateSkillAsync(client, "JavaScript", ct, "JS");
        (await client.PostAsJsonAsync("/api/employees", Body([java], displayName: "Java Person"), ct)).EnsureSuccessStatusCode();
        (await client.PostAsJsonAsync("/api/employees", Body([js], displayName: "Script Person", availability: "Partial"), ct)).EnsureSuccessStatusCode();

        async Task<string[]> Names(string query)
        {
            var page = await ReadJsonAsync(await client.GetAsync(new Uri($"/api/employees?{query}", UriKind.Relative), ct), ct);
            return page.GetProperty("items").EnumerateArray().Select(i => i.GetProperty("displayName").GetString()!).ToArray();
        }

        Assert.Equal(["Script Person"], await Names("q=js"));
        Assert.Equal(["Script Person"], await Names("q=JavaScript"));
        Assert.Equal(["Java Person"], await Names($"skillId={java}"));
        Assert.Equal(["Script Person"], await Names("availability=Partial"));
        Assert.Equal(["Java Person", "Script Person"], await Names("q=person"));
        Assert.Empty(await Names("q=%25"));
    }
}
