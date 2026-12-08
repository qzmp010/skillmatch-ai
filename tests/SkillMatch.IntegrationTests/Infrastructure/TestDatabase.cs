using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;
using Pgvector.EntityFrameworkCore;
using SkillMatch.Infrastructure.Persistence;

namespace SkillMatch.IntegrationTests.Infrastructure;

/// <summary>
/// Provides the guarded <c>skillmatch_test</c> connection string and applies the real application
/// migrations once per test run. Never touches the development database.
/// </summary>
public sealed class TestDatabase : IAsyncLifetime
{
    public string ConnectionString { get; }

    public NpgsqlDataSource DataSource { get; }

    public TestDatabase()
    {
        var configuration = new ConfigurationBuilder()
            .AddUserSecrets<TestDatabase>()
            .AddEnvironmentVariables()
            .Build();
        var connectionString = configuration.GetConnectionString("SkillMatchTest");
        TestDatabaseGuard.Verify(connectionString);
        ConnectionString = connectionString!;
        DataSource = PersistenceServiceCollectionExtensions.CreateDataSource(ConnectionString);
    }

    public SkillMatchDbContext CreateAppContext() =>
        new(new DbContextOptionsBuilder<SkillMatchDbContext>()
            .UseNpgsql(DataSource, o => o.UseVector())
            .Options);

    public async ValueTask InitializeAsync()
    {
        await using var db = CreateAppContext();
        await db.Database.MigrateAsync();
    }

    public ValueTask DisposeAsync() => DataSource.DisposeAsync();
}

[CollectionDefinition(Name)]
public sealed class TestDatabaseDefinition : ICollectionFixture<TestDatabase>
{
    public const string Name = "skillmatch_test database";
}
