using SkillMatch.Core.Domain;
using SkillMatch.Core.Skills;
using SkillMatch.Core.Validation;

namespace SkillMatch.Core.Dataset;

/// <summary>
/// Canonical form of validated input as it is persisted: names trimmed, empty optional text as null,
/// skill source defaulted to manual. Long text (summary, experience, description, evidence) is kept verbatim.
/// Used by the CRUD services and by fingerprints, so dataset records and stored rows compare equal.
/// </summary>
public static class InputNormalizer
{
    public static EmployeeInput Employee(EmployeeInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return new EmployeeInput(
            input.DisplayName?.Trim(),
            input.Title?.Trim(),
            NullIfBlank(input.Department),
            input.Summary ?? string.Empty,
            input.ExperienceText ?? string.Empty,
            input.TotalYears,
            input.Availability,
            (input.Skills ?? []).Select(s => s with
            {
                Evidence = string.IsNullOrWhiteSpace(s.Evidence) ? null : s.Evidence,
                Source = s.Source ?? SkillSource.Manual,
            }).ToList(),
            (input.Certifications ?? []).Select(c => new CertificationInput(c.Name?.Trim(), NullIfBlank(c.Issuer), c.Year)).ToList());
    }

    public static ProjectInput Project(ProjectInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        return input with
        {
            Name = input.Name?.Trim(),
            AvailabilityRequired = input.AvailabilityRequired ?? false,
            Skills = (input.Skills ?? []).Select(s => s with { Notes = string.IsNullOrWhiteSpace(s.Notes) ? null : s.Notes }).ToList(),
        };
    }

    public static string CleanSkillName(string name) => SkillNameNormalizer.Clean(name) ?? string.Empty;

    private static string? NullIfBlank(string? value) => string.IsNullOrWhiteSpace(value) ? null : value.Trim();
}
