namespace SkillMatch.Core.Domain;

/// <summary>Entities with UTC audit timestamps maintained by the persistence layer.</summary>
public interface ITimestamped
{
    DateTimeOffset CreatedAt { get; set; }

    DateTimeOffset UpdatedAt { get; set; }
}

/// <summary>Fictional employee profile (synthetic data only).</summary>
public sealed class Employee : ITimestamped
{
    public Guid Id { get; set; }
    public string DisplayName { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public string? Department { get; set; }
    public string Summary { get; set; } = string.Empty;
    public string ExperienceText { get; set; } = string.Empty;
    public decimal? TotalYears { get; set; }
    public string Availability { get; set; } = Domain.Availability.Unknown;
    public DateTimeOffset? ArchivedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public List<EmployeeSkill> Skills { get; set; } = [];
    public List<EmployeeCertification> Certifications { get; set; } = [];
}

/// <summary>Confirmed structured skill of an employee. Proficiency and years are optional and never inferred.</summary>
public sealed class EmployeeSkill
{
    public Guid EmployeeId { get; set; }
    public Guid SkillId { get; set; }
    public Skill? Skill { get; set; }
    public int? Proficiency { get; set; }
    public decimal? Years { get; set; }
    public string? Evidence { get; set; }
    public string Source { get; set; } = SkillSource.Manual;
}

/// <summary>Synthetic certification entry.</summary>
public sealed class EmployeeCertification
{
    public Guid Id { get; set; }
    public Guid EmployeeId { get; set; }
    public string Name { get; set; } = string.Empty;
    public string? Issuer { get; set; }
    public int? Year { get; set; }
}

/// <summary>Canonical skill in the catalog.</summary>
public sealed class Skill : ITimestamped
{
    public Guid Id { get; set; }
    public string CanonicalName { get; set; } = string.Empty;
    public string NormalizedName { get; set; } = string.Empty;
    public string? Category { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public List<SkillAlias> Aliases { get; set; } = [];
}

/// <summary>Alternative name for a canonical skill. Normalized aliases are unique and never equal another canonical name.</summary>
public sealed class SkillAlias
{
    public Guid Id { get; set; }
    public Guid SkillId { get; set; }
    public string Alias { get; set; } = string.Empty;
    public string NormalizedAlias { get; set; } = string.Empty;
    public DateTimeOffset CreatedAt { get; set; }
}

/// <summary>Fictional software/IT project.</summary>
public sealed class Project : ITimestamped
{
    public Guid Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Description { get; set; } = string.Empty;
    public decimal? MinimumYears { get; set; }
    public bool AvailabilityRequired { get; set; }
    public string Status { get; set; } = ProjectStatus.Draft;
    public DateOnly? StartDate { get; set; }
    public DateOnly? EndDate { get; set; }
    public DateTimeOffset? ArchivedAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset UpdatedAt { get; set; }
    public List<ProjectSkill> Skills { get; set; } = [];
}

/// <summary>Required or preferred skill of a project (one row per skill).</summary>
public sealed class ProjectSkill
{
    public Guid ProjectId { get; set; }
    public Guid SkillId { get; set; }
    public Skill? Skill { get; set; }
    public string Kind { get; set; } = SkillKind.Required;
    public string? Notes { get; set; }
}
