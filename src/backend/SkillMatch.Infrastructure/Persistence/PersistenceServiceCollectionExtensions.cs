using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Npgsql;
using Pgvector.EntityFrameworkCore;
using SkillMatch.Infrastructure.Catalog;
using SkillMatch.Infrastructure.Employees;
using SkillMatch.Infrastructure.Projects;
using SkillMatch.Infrastructure.Seeding;

namespace SkillMatch.Infrastructure.Persistence;

public static class PersistenceServiceCollectionExtensions
{
    /// <summary>Registers the Npgsql data source (with the pgvector type handler), the EF Core context and the domain services.</summary>
    public static IServiceCollection AddSkillMatchPersistence(this IServiceCollection services, string connectionString)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(connectionString);

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton(_ => CreateDataSource(connectionString));
        services.AddDbContext<SkillMatchDbContext>((sp, options) =>
            options.UseNpgsql(sp.GetRequiredService<NpgsqlDataSource>(), npgsql => npgsql.UseVector()));
        services.AddScoped<IDatabaseHealthProbe, DatabaseHealthProbe>();
        services.AddScoped<SkillCatalogService>();
        services.AddScoped<EmployeeService>();
        services.AddScoped<ProjectService>();
        services.AddScoped<SeedService>();
        services.AddScoped<DatasetVerifier>();
        return services;
    }

    public static NpgsqlDataSource CreateDataSource(string connectionString)
    {
        var builder = new NpgsqlDataSourceBuilder(connectionString);
        builder.UseVector();
        return builder.Build();
    }
}
