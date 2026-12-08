using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using SkillMatch.Core.Domain;
using SkillMatch.Core.Validation;

namespace SkillMatch.Infrastructure.Persistence.Configurations;

// DB constraints mirror the API validation (defense in depth): length caps, enum CHECKs, numeric ranges,
// date order, uniqueness and FKs. Archive is a timestamp; nothing is hard-deleted by the application.

internal sealed class EmployeeConfiguration : IEntityTypeConfiguration<Employee>
{
    public void Configure(EntityTypeBuilder<Employee> b)
    {
        b.ToTable("employees", t =>
        {
            t.HasCheckConstraint("ck_employees_availability", "availability IN ('Available','Partial','Unavailable','Unknown')");
            t.HasCheckConstraint("ck_employees_total_years", "total_years IS NULL OR (total_years >= 0 AND total_years <= 60)");
        });
        b.HasKey(e => e.Id);
        b.Property(e => e.Id).ValueGeneratedNever();
        b.Property(e => e.DisplayName).HasMaxLength(FieldLimits.DisplayName).IsRequired();
        b.Property(e => e.Title).HasMaxLength(FieldLimits.Title).IsRequired();
        b.Property(e => e.Department).HasMaxLength(FieldLimits.Department);
        b.Property(e => e.Summary).HasMaxLength(FieldLimits.Summary).IsRequired();
        b.Property(e => e.ExperienceText).HasMaxLength(FieldLimits.ExperienceText).IsRequired();
        b.Property(e => e.TotalYears).HasPrecision(4, 1);
        b.Property(e => e.Availability).HasMaxLength(16).IsRequired();
        b.HasMany(e => e.Skills).WithOne().HasForeignKey(s => s.EmployeeId).OnDelete(DeleteBehavior.Cascade);
        b.HasMany(e => e.Certifications).WithOne().HasForeignKey(c => c.EmployeeId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(e => e.ArchivedAt);
        b.HasIndex(e => e.DisplayName);
    }
}

internal sealed class EmployeeSkillConfiguration : IEntityTypeConfiguration<EmployeeSkill>
{
    public void Configure(EntityTypeBuilder<EmployeeSkill> b)
    {
        b.ToTable("employee_skills", t =>
        {
            t.HasCheckConstraint("ck_employee_skills_proficiency", "proficiency IS NULL OR (proficiency BETWEEN 1 AND 4)");
            t.HasCheckConstraint("ck_employee_skills_years", "years IS NULL OR (years >= 0 AND years <= 60)");
            t.HasCheckConstraint("ck_employee_skills_source", "source IN ('manual','ai_confirmed')");
        });
        b.HasKey(s => new { s.EmployeeId, s.SkillId });
        b.Property(s => s.Years).HasPrecision(4, 1);
        b.Property(s => s.Evidence).HasMaxLength(FieldLimits.Evidence);
        b.Property(s => s.Source).HasMaxLength(16).IsRequired();
        b.HasOne(s => s.Skill).WithMany().HasForeignKey(s => s.SkillId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(s => s.SkillId);
    }
}

internal sealed class EmployeeCertificationConfiguration : IEntityTypeConfiguration<EmployeeCertification>
{
    public void Configure(EntityTypeBuilder<EmployeeCertification> b)
    {
        b.ToTable("employee_certifications", t =>
            t.HasCheckConstraint("ck_employee_certifications_year", "year IS NULL OR (year BETWEEN 1970 AND 2100)"));
        b.HasKey(c => c.Id);
        b.Property(c => c.Id).ValueGeneratedNever();
        b.Property(c => c.Name).HasMaxLength(FieldLimits.CertificationName).IsRequired();
        b.Property(c => c.Issuer).HasMaxLength(FieldLimits.CertificationIssuer);
        b.HasIndex(c => c.EmployeeId);
    }
}

internal sealed class SkillConfiguration : IEntityTypeConfiguration<Skill>
{
    public void Configure(EntityTypeBuilder<Skill> b)
    {
        b.ToTable("skills");
        b.HasKey(s => s.Id);
        b.Property(s => s.Id).ValueGeneratedNever();
        b.Property(s => s.CanonicalName).HasMaxLength(FieldLimits.SkillName).IsRequired();
        b.Property(s => s.NormalizedName).HasMaxLength(FieldLimits.SkillName).IsRequired();
        b.Property(s => s.Category).HasMaxLength(FieldLimits.SkillCategory);
        b.HasIndex(s => s.NormalizedName).IsUnique();
        b.HasMany(s => s.Aliases).WithOne().HasForeignKey(a => a.SkillId).OnDelete(DeleteBehavior.Cascade);
    }
}

internal sealed class SkillAliasConfiguration : IEntityTypeConfiguration<SkillAlias>
{
    public void Configure(EntityTypeBuilder<SkillAlias> b)
    {
        b.ToTable("skill_aliases");
        b.HasKey(a => a.Id);
        b.Property(a => a.Id).ValueGeneratedNever();
        b.Property(a => a.Alias).HasMaxLength(FieldLimits.SkillName).IsRequired();
        b.Property(a => a.NormalizedAlias).HasMaxLength(FieldLimits.SkillName).IsRequired();
        b.HasIndex(a => a.NormalizedAlias).IsUnique();
        b.HasIndex(a => a.SkillId);
    }
}

internal sealed class ProjectConfiguration : IEntityTypeConfiguration<Project>
{
    public void Configure(EntityTypeBuilder<Project> b)
    {
        b.ToTable("projects", t =>
        {
            t.HasCheckConstraint("ck_projects_status", "status IN ('Draft','Active','Completed')");
            t.HasCheckConstraint("ck_projects_minimum_years", "minimum_years IS NULL OR (minimum_years >= 0 AND minimum_years <= 40)");
            t.HasCheckConstraint("ck_projects_dates", "start_date IS NULL OR end_date IS NULL OR end_date >= start_date");
        });
        b.HasKey(p => p.Id);
        b.Property(p => p.Id).ValueGeneratedNever();
        b.Property(p => p.Name).HasMaxLength(FieldLimits.ProjectName).IsRequired();
        b.Property(p => p.Description).HasMaxLength(FieldLimits.ProjectDescription).IsRequired();
        b.Property(p => p.MinimumYears).HasPrecision(4, 1);
        b.Property(p => p.AvailabilityRequired).IsRequired().HasDefaultValue(false);
        b.Property(p => p.Status).HasMaxLength(16).IsRequired();
        b.HasMany(p => p.Skills).WithOne().HasForeignKey(s => s.ProjectId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(p => p.ArchivedAt);
        b.HasIndex(p => p.Name);
    }
}

internal sealed class ProjectSkillConfiguration : IEntityTypeConfiguration<ProjectSkill>
{
    public void Configure(EntityTypeBuilder<ProjectSkill> b)
    {
        // PK (project_id, skill_id): one row per skill, so Required and Preferred are mutually exclusive.
        b.ToTable("project_skills", t => t.HasCheckConstraint("ck_project_skills_kind", "kind IN ('Required','Preferred')"));
        b.HasKey(s => new { s.ProjectId, s.SkillId });
        b.Property(s => s.Kind).HasMaxLength(16).IsRequired();
        b.Property(s => s.Notes).HasMaxLength(FieldLimits.ProjectSkillNotes);
        b.HasOne(s => s.Skill).WithMany().HasForeignKey(s => s.SkillId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(s => s.SkillId);
    }
}
