using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SkillMatch.Core.Domain;

namespace SkillMatch.Infrastructure.Persistence.Configurations;

// SM-04 embedding cache tables (DATABASE_SCHEMA): one row per entity, vector(768), no ANN index (exact search).

internal static class EmbeddingColumns
{
    public const int Dimensions = 768;

    public static void Configure<T>(EntityTypeBuilder<T> b, string table, string role)
        where T : EmbeddingRow
    {
        b.ToTable(table, t =>
        {
            t.HasCheckConstraint($"ck_{table}_prompt_role", $"prompt_role = '{role}'");
            t.HasCheckConstraint($"ck_{table}_dimensions", $"dimensions = {Dimensions}");
            t.HasCheckConstraint($"ck_{table}_input_hash", "char_length(input_hash) = 64");
            t.HasCheckConstraint($"ck_{table}_prompt_eval_count", "prompt_eval_count IS NULL OR prompt_eval_count >= 0");
        });
        b.Property(e => e.Embedding).HasColumnType($"vector({Dimensions})").IsRequired();
        b.Property(e => e.ModelId).HasMaxLength(200).IsRequired();
        b.Property(e => e.ModelDigest).HasMaxLength(100).IsRequired();
        b.Property(e => e.TemplateVersion).HasMaxLength(32).IsRequired();
        b.Property(e => e.PromptRole).HasMaxLength(16).IsRequired();
        b.Property(e => e.InputHash).HasMaxLength(64).IsFixedLength().IsRequired();
    }
}

internal sealed class EmployeeEmbeddingConfiguration : IEntityTypeConfiguration<EmployeeEmbedding>
{
    public void Configure(EntityTypeBuilder<EmployeeEmbedding> b)
    {
        EmbeddingColumns.Configure(b, "employee_embeddings", "document");
        b.HasKey(e => e.EmployeeId);
        b.HasOne<Employee>().WithOne().HasForeignKey<EmployeeEmbedding>(e => e.EmployeeId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class ProjectEmbeddingConfiguration : IEntityTypeConfiguration<ProjectEmbedding>
{
    public void Configure(EntityTypeBuilder<ProjectEmbedding> b)
    {
        EmbeddingColumns.Configure(b, "project_embeddings", "query");
        b.HasKey(e => e.ProjectId);
        b.HasOne<Project>().WithOne().HasForeignKey<ProjectEmbedding>(e => e.ProjectId).OnDelete(DeleteBehavior.Cascade);
    }
}
