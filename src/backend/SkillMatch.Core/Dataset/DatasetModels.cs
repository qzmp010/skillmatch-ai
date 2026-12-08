using SkillMatch.Core.Validation;

namespace SkillMatch.Core.Dataset;

// Authoring format of data/synthetic/v1/*.json. Records reference skills by their stable key
// (e.g. "skill-java") for readability; the loader resolves keys to skill IDs.

public sealed record SkillsFile(string DatasetVersion, IReadOnlyList<DatasetSkill> Skills);

public sealed record DatasetSkill(string Key, Guid Id, string Name, string? Category, IReadOnlyList<string>? Aliases);

public sealed record EmployeesFile(string DatasetVersion, IReadOnlyList<DatasetEmployee> Employees);

public sealed record DatasetEmployee(
    string Key,
    Guid Id,
    string DisplayName,
    string Title,
    string? Department,
    string Summary,
    string ExperienceText,
    decimal? TotalYears,
    string Availability,
    IReadOnlyList<DatasetEmployeeSkill> Skills,
    IReadOnlyList<CertificationInput>? Certifications);

public sealed record DatasetEmployeeSkill(string Skill, int? Proficiency = null, decimal? Years = null, string? Evidence = null);

public sealed record ProjectsFile(string DatasetVersion, IReadOnlyList<DatasetProject> Projects);

public sealed record DatasetProject(
    string Key,
    Guid Id,
    string Name,
    string Description,
    decimal? MinimumYears,
    bool AvailabilityRequired,
    string Status,
    DateOnly? StartDate,
    DateOnly? EndDate,
    IReadOnlyList<string> Required,
    IReadOnlyList<string> Preferred);
