namespace SkillMatch.Core.Validation;

// Request shapes shared by the API (JSON bodies) and the seed (dataset records). Enum-like values are
// strings so that invalid values produce a field-level 400 instead of a JSON binding failure.

public sealed record EmployeeSkillInput(Guid SkillId, int? Proficiency = null, decimal? Years = null, string? Evidence = null, string? Source = null);

public sealed record CertificationInput(string? Name, string? Issuer = null, int? Year = null);

public sealed record EmployeeInput(
    string? DisplayName,
    string? Title,
    string? Department,
    string? Summary,
    string? ExperienceText,
    decimal? TotalYears,
    string? Availability,
    IReadOnlyList<EmployeeSkillInput>? Skills,
    IReadOnlyList<CertificationInput>? Certifications);

public sealed record ProjectSkillInput(Guid SkillId, string? Kind, string? Notes = null);

public sealed record ProjectInput(
    string? Name,
    string? Description,
    decimal? MinimumYears,
    bool? AvailabilityRequired,
    string? Status,
    DateOnly? StartDate,
    DateOnly? EndDate,
    IReadOnlyList<ProjectSkillInput>? Skills);

public sealed record SkillInput(string? Name, string? Category);

public sealed record SkillAliasInput(string? Alias);
