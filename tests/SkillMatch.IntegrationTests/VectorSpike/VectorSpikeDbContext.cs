using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Npgsql;
using Pgvector;
using Pgvector.EntityFrameworkCore;

namespace SkillMatch.IntegrationTests.VectorSpike;

/// <summary>
/// TEST-ONLY context for the D19 compatibility spike: Pgvector.EntityFrameworkCore on EF Core 10.
/// Lives in its own schema (<c>vector_spike</c>) with its own migrations history in <c>skillmatch_test</c>.
/// </summary>
public sealed class VectorSpikeDbContext(DbContextOptions<VectorSpikeDbContext> options) : DbContext(options)
{
    public const string Schema = "vector_spike";

    public DbSet<VectorProbe> Probes => Set<VectorProbe>();

    public static DbContextOptions<VectorSpikeDbContext> CreateOptions(NpgsqlDataSource dataSource) =>
        new DbContextOptionsBuilder<VectorSpikeDbContext>()
            .UseNpgsql(dataSource, o => o.UseVector().MigrationsHistoryTable("__EFMigrationsHistory", Schema))
            .Options;

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasDefaultSchema(Schema);
        modelBuilder.HasPostgresExtension("vector");
        modelBuilder.Entity<VectorProbe>(e =>
        {
            e.ToTable("vector_probes");
            e.HasKey(p => p.Id);
            e.Property(p => p.Label).HasMaxLength(32).IsRequired();
            e.Property(p => p.Embedding).HasColumnType("vector(3)").IsRequired();
        });
    }
}

public sealed class VectorProbe
{
    public Guid Id { get; set; }

    public required string Label { get; set; }

    public required Vector Embedding { get; set; }
}

/// <summary>Design-time factory used only to scaffold the spike migration (no connection is opened).</summary>
public sealed class VectorSpikeDesignTimeFactory : IDesignTimeDbContextFactory<VectorSpikeDbContext>
{
    public VectorSpikeDbContext CreateDbContext(string[] args)
    {
        var builder = new NpgsqlDataSourceBuilder("Host=127.0.0.1;Port=5433;Database=skillmatch_test");
        builder.UseVector();
        return new VectorSpikeDbContext(VectorSpikeDbContext.CreateOptions(builder.Build()));
    }
}
