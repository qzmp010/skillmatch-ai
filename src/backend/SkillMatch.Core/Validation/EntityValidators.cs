using SkillMatch.Core.Extraction;
using SkillMatch.Core.Domain;

namespace SkillMatch.Core.Validation;

/// <summary>
/// Pure server-side validation for employee, project and skill input. Skill existence (foreign keys)
/// is checked by the persistence layer, which knows the catalog.
/// </summary>
public static class EntityValidators
{
    public static ValidationErrors ValidateEmployee(EmployeeInput input, int currentYear)
    {
        ArgumentNullException.ThrowIfNull(input);
        var errors = new ValidationErrors();
        errors.RequiredText("displayName", input.DisplayName?.Trim(), FieldLimits.DisplayName);
        errors.RequiredText("title", input.Title?.Trim(), FieldLimits.Title);
        errors.MaxLength("department", input.Department?.Trim(), FieldLimits.Department);
        errors.MaxLength("summary", input.Summary, FieldLimits.Summary);
        errors.MaxLength("experienceText", input.ExperienceText, FieldLimits.ExperienceText);
        errors.Years("totalYears", input.TotalYears, FieldLimits.MaxYears);
        errors.OneOf("availability", input.Availability, Availability.All, required: true);

        var skills = input.Skills ?? [];
        if (skills.Count > FieldLimits.MaxEmployeeSkills)
        {
            errors.Add("skills", $"At most {FieldLimits.MaxEmployeeSkills} skills are allowed (got {skills.Count}).");
        }

        var seen = new HashSet<Guid>();
        for (var i = 0; i < skills.Count; i++)
        {
            var s = skills[i];
            var path = $"skills[{i}]";
            if (s is null)
            {
                errors.Add(path, "Skill entry is required.");
                continue;
            }

            if (s.SkillId == Guid.Empty)
            {
                errors.Add($"{path}.skillId", "A skill must be selected.");
            }
            else if (!seen.Add(s.SkillId))
            {
                errors.Add($"{path}.skillId", "This skill is listed more than once.");
            }

            if (s.Proficiency is { } p && (p < FieldLimits.MinProficiency || p > FieldLimits.MaxProficiency))
            {
                errors.Add($"{path}.proficiency", $"Must be between {FieldLimits.MinProficiency} and {FieldLimits.MaxProficiency}.");
            }

            errors.Years($"{path}.years", s.Years, FieldLimits.MaxYears);
            errors.MaxLength($"{path}.evidence", s.Evidence, FieldLimits.Evidence);
            errors.OneOf($"{path}.source", s.Source, SkillSource.All, required: false);
            if (s.Source == SkillSource.AiConfirmed)
            {
                // SM-05 (D83): an AI-confirmed skill keeps an evidence excerpt that is still in the current experience text
                // (whitespace-normalized, case-sensitive). Whether it names the skill is checked against the catalog
                // (SkillReferences.CheckAiEvidenceAsync). This checks consistency, not that Claude produced the suggestion.
                if (string.IsNullOrWhiteSpace(s.Evidence))
                {
                    errors.Add($"{path}.evidence", "An AI-confirmed skill needs its evidence excerpt. Use source 'manual' for a skill without evidence.");
                }
                else if (!EvidenceText.IsInSource(s.Evidence, input.ExperienceText ?? string.Empty))
                {
                    errors.Add($"{path}.evidence", "The evidence of an AI-confirmed skill must appear in the current experience text. Re-run extraction, remove the skill, or make it manual.");
                }
            }
        }

        var certifications = input.Certifications ?? [];
        if (certifications.Count > FieldLimits.MaxCertifications)
        {
            errors.Add("certifications", $"At most {FieldLimits.MaxCertifications} certifications are allowed (got {certifications.Count}).");
        }

        for (var i = 0; i < certifications.Count; i++)
        {
            var c = certifications[i];
            var path = $"certifications[{i}]";
            if (c is null)
            {
                errors.Add(path, "Certification entry is required.");
                continue;
            }

            errors.RequiredText($"{path}.name", c.Name?.Trim(), FieldLimits.CertificationName);
            errors.MaxLength($"{path}.issuer", c.Issuer?.Trim(), FieldLimits.CertificationIssuer);
            if (c.Year is { } y && (y < FieldLimits.MinCertificationYear || y > currentYear + 1))
            {
                errors.Add($"{path}.year", $"Must be between {FieldLimits.MinCertificationYear} and {currentYear + 1}.");
            }
        }

        return errors;
    }

    public static ValidationErrors ValidateProject(ProjectInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var errors = new ValidationErrors();
        errors.RequiredText("name", input.Name?.Trim(), FieldLimits.ProjectName);
        errors.RequiredText("description", input.Description, FieldLimits.ProjectDescription);
        errors.Years("minimumYears", input.MinimumYears, FieldLimits.MaxMinimumYears);
        errors.OneOf("status", input.Status, ProjectStatus.All, required: true);
        if (input.StartDate is { } start && input.EndDate is { } end && end < start)
        {
            errors.Add("endDate", "End date must be on or after the start date.");
        }

        var skills = input.Skills ?? [];
        if (skills.Count > FieldLimits.MaxProjectSkills)
        {
            errors.Add("skills", $"At most {FieldLimits.MaxProjectSkills} skills are allowed (got {skills.Count}).");
        }

        var seen = new HashSet<Guid>();
        for (var i = 0; i < skills.Count; i++)
        {
            var s = skills[i];
            var path = $"skills[{i}]";
            if (s is null)
            {
                errors.Add(path, "Skill entry is required.");
                continue;
            }

            if (s.SkillId == Guid.Empty)
            {
                errors.Add($"{path}.skillId", "A skill must be selected.");
            }
            else if (!seen.Add(s.SkillId))
            {
                // One row per skill: a skill cannot be both Required and Preferred (or listed twice).
                errors.Add($"{path}.skillId", "A skill can appear only once, as either Required or Preferred.");
            }

            errors.OneOf($"{path}.kind", s.Kind, SkillKind.All, required: true);
            errors.MaxLength($"{path}.notes", s.Notes, FieldLimits.ProjectSkillNotes);
        }

        return errors;
    }

    public static ValidationErrors ValidateSkill(SkillInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var errors = new ValidationErrors();
        errors.RequiredText("name", Skills.SkillNameNormalizer.Clean(input.Name), FieldLimits.SkillName);
        errors.MaxLength("category", input.Category?.Trim(), FieldLimits.SkillCategory);
        return errors;
    }

    public static ValidationErrors ValidateAlias(SkillAliasInput input)
    {
        ArgumentNullException.ThrowIfNull(input);
        var errors = new ValidationErrors();
        errors.RequiredText("alias", Skills.SkillNameNormalizer.Clean(input.Alias), FieldLimits.SkillName);
        return errors;
    }
}
