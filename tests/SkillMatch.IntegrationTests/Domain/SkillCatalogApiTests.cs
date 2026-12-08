using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using SkillMatch.IntegrationTests.Infrastructure;
using static SkillMatch.IntegrationTests.Infrastructure.DomainTestSupport;

namespace SkillMatch.IntegrationTests.Domain;

[Collection(TestDatabaseDefinition.Name)]
public sealed class SkillCatalogApiTests(TestDatabase database)
{
    [Fact]
    public async Task Duplicate_names_and_alias_collisions_return_409_with_the_existing_skill()
    {
        var ct = TestContext.Current.CancellationToken;
        await ResetDomainTablesAsync(database, ct);
        await using var factory = CreateFactory(database);
        using var client = factory.CreateClient();
        var java = await CreateSkillAsync(client, "Java", ct);
        var js = await CreateSkillAsync(client, "JavaScript", ct, "JS");

        // Canonical duplicate (case/whitespace-insensitive).
        using var dup = await client.PostAsJsonAsync("/api/skills", new { name = "  java " }, ct);
        Assert.Equal(HttpStatusCode.Conflict, dup.StatusCode);
        Assert.Equal(java, (await ReadJsonAsync(dup, ct)).GetProperty("existingSkillId").GetGuid());

        // New skill equal to an existing alias.
        using var aliasAsName = await client.PostAsJsonAsync("/api/skills", new { name = "js" }, ct);
        Assert.Equal(HttpStatusCode.Conflict, aliasAsName.StatusCode);
        Assert.Equal(js, (await ReadJsonAsync(aliasAsName, ct)).GetProperty("existingSkillId").GetGuid());

        // Alias equal to another skill's canonical name, or an existing alias.
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync($"/api/skills/{java}/aliases", new { alias = "JavaScript" }, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await client.PostAsJsonAsync($"/api/skills/{java}/aliases", new { alias = "JS" }, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await client.PostAsJsonAsync($"/api/skills/{Guid.NewGuid()}/aliases", new { alias = "x" }, ct)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync("/api/skills", new { name = new string('n', 101) }, ct)).StatusCode);

        // Java and JavaScript remain distinct; punctuation is meaningful.
        var csharp = await CreateSkillAsync(client, "C#", ct);
        var c = await CreateSkillAsync(client, "C", ct);
        Assert.NotEqual(csharp, c);

        var search = await ReadJsonAsync(await client.GetAsync(new Uri("/api/skills?q=js", UriKind.Relative), ct), ct);
        Assert.Equal(["JavaScript"], search.EnumerateArray().Select(s => s.GetProperty("canonicalName").GetString()).ToArray());
        var javaSearch = await ReadJsonAsync(await client.GetAsync(new Uri("/api/skills?q=java", UriKind.Relative), ct), ct);
        Assert.Equal("Java", javaSearch[0].GetProperty("canonicalName").GetString()); // exact match ranked first
    }

    [Fact]
    public async Task Concurrent_conflicting_catalog_mutations_never_leave_a_cross_table_duplicate()
    {
        var ct = TestContext.Current.CancellationToken;
        await ResetDomainTablesAsync(database, ct);
        await using var factory = CreateFactory(database);
        using var client1 = factory.CreateClient();
        using var client2 = factory.CreateClient();

        for (var i = 0; i < 20; i++)
        {
            var other = await CreateSkillAsync(client1, $"Other {i}", ct);
            var name = $"Foo {i}";
            var createTask = client1.PostAsJsonAsync("/api/skills", new { name }, ct);
            var aliasTask = client2.PostAsJsonAsync($"/api/skills/{other}/aliases", new { alias = name.ToUpperInvariant() }, ct);
            using var created = await createTask;
            using var aliased = await aliasTask;
            var statuses = new[] { created.StatusCode, aliased.StatusCode }.Order().ToArray();
            Assert.Equal([HttpStatusCode.Created, HttpStatusCode.Conflict], statuses);

            await using var db = database.CreateAppContext();
            var normalized = name.ToLowerInvariant();
            var uses = await db.Skills.CountAsync(s => s.NormalizedName == normalized, ct)
                + await db.SkillAliases.CountAsync(a => a.NormalizedAlias == normalized, ct);
            Assert.Equal(1, uses);
        }
    }
}
