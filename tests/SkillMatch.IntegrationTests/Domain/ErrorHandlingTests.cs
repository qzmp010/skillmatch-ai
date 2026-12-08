using System.Net;
using System.Net.Http.Json;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using SkillMatch.Infrastructure.Persistence;
using SkillMatch.IntegrationTests.Infrastructure;
using static SkillMatch.IntegrationTests.Infrastructure.DomainTestSupport;

namespace SkillMatch.IntegrationTests.Domain;

/// <summary>
/// N5 / D48 regression: <c>ThrowOnBadRequest = false</c> turns only request-binding failures into 400.
/// Unexpected server failures must still be 500 ProblemDetails, never a client error, and never leak details.
/// </summary>
[Collection(TestDatabaseDefinition.Name)]
public sealed class ErrorHandlingTests(TestDatabase database)
{
    [Fact]
    public async Task Wrongly_typed_json_returns_400()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var factory = CreateFactory(database);
        using var client = factory.CreateClient();
        using var content = new StringContent("{\"name\": 42, \"availabilityRequired\": \"maybe\"}", System.Text.Encoding.UTF8, "application/json");
        using var r = await client.PostAsync(new Uri("/api/projects", UriKind.Relative), content, ct);
        Assert.Equal(HttpStatusCode.BadRequest, r.StatusCode);
        Assert.DoesNotContain("   at ", await r.Content.ReadAsStringAsync(ct), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Unexpected_server_failure_returns_500_not_400()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var baseFactory = CreateFactory(database);
        // TEST-ONLY: the domain endpoints get a data source pointing at a closed loopback port, so every query
        // throws NpgsqlException (a server-side failure). The guarded test DB is still the configured one.
        await using var factory = baseFactory.WithWebHostBuilder(b => b.ConfigureTestServices(services =>
        {
            services.RemoveAll<NpgsqlDataSource>();
            services.AddSingleton(_ => PersistenceServiceCollectionExtensions.CreateDataSource(
                "Host=127.0.0.1;Port=1;Database=unreachable;Username=none;Password=none;Timeout=2"));
        }));
        using var client = factory.CreateClient();

        using var list = await client.GetAsync(new Uri("/api/employees", UriKind.Relative), ct);
        Assert.Equal(HttpStatusCode.InternalServerError, list.StatusCode);
        var text = await list.Content.ReadAsStringAsync(ct);
        Assert.DoesNotContain("   at ", text, StringComparison.Ordinal);
        Assert.DoesNotContain("Password", text, StringComparison.OrdinalIgnoreCase);

        // A well-formed body that fails on the server is also 500, not 400.
        using var create = await client.PostAsJsonAsync("/api/skills", new { name = "Fictional Skill" }, ct);
        Assert.Equal(HttpStatusCode.InternalServerError, create.StatusCode);
    }
}
