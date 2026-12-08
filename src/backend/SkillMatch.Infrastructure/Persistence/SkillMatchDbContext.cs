using Microsoft.EntityFrameworkCore;

namespace SkillMatch.Infrastructure.Persistence;

/// <summary>
/// Application database context. SM-01 only enables the pgvector extension;
/// domain tables are added by later milestones through migrations.
/// </summary>
public sealed class SkillMatchDbContext(DbContextOptions<SkillMatchDbContext> options) : DbContext(options)
{
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        modelBuilder.HasPostgresExtension("vector");
    }
}
