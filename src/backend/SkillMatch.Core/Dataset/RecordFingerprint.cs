using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SkillMatch.Core.Validation;

namespace SkillMatch.Core.Dataset;

/// <summary>
/// SHA-256 fingerprint of the evaluation-relevant content of one employee or project, computed the same
/// way from dataset records and from stored rows. Used by the non-destructive seed (identical vs locally
/// modified) and by <c>dataset verify-db</c>, which SM-06 reuses to refuse evaluating diverged records.
/// Skill lists are order-independent; decimals are scale-normalized (5 == 5.0).
/// </summary>
public static class RecordFingerprint
{
    private static readonly JsonSerializerOptions Options = new() { WriteIndented = false };

    public static string Employee(EmployeeInput input, bool archived)
    {
        var e = InputNormalizer.Employee(input);
        var canonical = new
        {
            kind = "employee",
            displayName = e.DisplayName,
            title = e.Title,
            department = e.Department,
            summary = e.Summary,
            experienceText = e.ExperienceText,
            totalYears = Dec(e.TotalYears),
            availability = e.Availability,
            archived,
            skills = e.Skills!.OrderBy(s => s.SkillId)
                .Select(s => new { skillId = s.SkillId, s.Proficiency, years = Dec(s.Years), s.Evidence, s.Source }).ToList(),
            certifications = e.Certifications!
                .Select(c => new { c.Name, c.Issuer, c.Year })
                .OrderBy(c => c.Name, StringComparer.Ordinal).ThenBy(c => c.Issuer, StringComparer.Ordinal).ThenBy(c => c.Year)
                .ToList(),
        };
        return Hash(canonical);
    }

    public static string Project(ProjectInput input, bool archived)
    {
        var p = InputNormalizer.Project(input);
        var canonical = new
        {
            kind = "project",
            name = p.Name,
            description = p.Description,
            minimumYears = Dec(p.MinimumYears),
            availabilityRequired = p.AvailabilityRequired,
            status = p.Status,
            startDate = p.StartDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            endDate = p.EndDate?.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture),
            archived,
            skills = p.Skills!.OrderBy(s => s.SkillId).Select(s => new { skillId = s.SkillId, s.Kind, s.Notes }).ToList(),
        };
        return Hash(canonical);
    }

    internal static string? Dec(decimal? value) =>
        value?.ToString("0.############################", CultureInfo.InvariantCulture);

    private static string Hash(object canonical) =>
        Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(JsonSerializer.Serialize(canonical, Options))));
}
