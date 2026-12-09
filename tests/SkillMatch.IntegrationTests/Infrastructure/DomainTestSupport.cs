using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using SkillMatch.Core.Dataset;
using SkillMatch.IntegrationTests.Health;

namespace SkillMatch.IntegrationTests.Infrastructure;

/// <summary>Helpers for SM-02 domain tests against the guarded skillmatch_test database.</summary>
public static class DomainTestSupport
{
    /// <summary>
    /// Empties only the SM-02 domain tables and the SM-04 embedding tables, and only after the guard confirms loopback:5433/skillmatch_test.
    /// Never touches the development database.
    /// </summary>
    public static async Task ResetDomainTablesAsync(TestDatabase database, CancellationToken ct)
    {
        TestDatabaseGuard.Verify(database.ConnectionString);
        await using var db = database.CreateAppContext();
        var name = db.Database.GetDbConnection().Database;
        if (!string.Equals(name, TestDatabaseGuard.RequiredDatabase, StringComparison.Ordinal))
        {
            throw new InvalidOperationException($"Refusing to reset '{name}'.");
        }

        await db.Database.ExecuteSqlRawAsync(
            "TRUNCATE TABLE employee_embeddings, project_embeddings, employee_skills, employee_certifications, project_skills, skill_aliases, employees, projects, skills",
            ct);
    }

    public static HealthApiFactory CreateFactory(TestDatabase database) => new(database.ConnectionString, new CountingFakeOllamaClient());

    public static async Task<Guid> CreateSkillAsync(HttpClient client, string name, CancellationToken ct, params string[] aliases)
    {
        using var response = await client.PostAsJsonAsync("/api/skills", new { name }, ct);
        response.EnsureSuccessStatusCode();
        var id = (await response.Content.ReadFromJsonAsync<JsonElement>(ct)).GetProperty("id").GetGuid();
        foreach (var alias in aliases)
        {
            using var a = await client.PostAsJsonAsync($"/api/skills/{id}/aliases", new { alias }, ct);
            a.EnsureSuccessStatusCode();
        }

        return id;
    }

    public static async Task<JsonElement> ReadJsonAsync(HttpResponseMessage response, CancellationToken ct) =>
        await response.Content.ReadFromJsonAsync<JsonElement>(ct);

    public static string RepoRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "SkillMatch.slnx")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("Repository root not found.");
    }

    public static SyntheticDataset LoadDataset() => SyntheticDataset.Load(Path.Combine(RepoRoot(), "data", "synthetic", "v1"));
}
