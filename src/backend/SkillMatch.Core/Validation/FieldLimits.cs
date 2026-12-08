namespace SkillMatch.Core.Validation;

/// <summary>
/// Input caps (API_SPEC, D18). Lengths are .NET string lengths (UTF-16 code units), which match the
/// JavaScript <c>string.length</c> used by the UI counters. Over-limit input is rejected, never truncated.
/// </summary>
public static class FieldLimits
{
    public const int DisplayName = 120;
    public const int Title = 120;
    public const int Department = 80;
    public const int Summary = 1_000;
    public const int ExperienceText = 4_000;
    public const int Evidence = 500;
    public const int CertificationName = 200;
    public const int CertificationIssuer = 120;
    public const int ProjectName = 200;
    public const int ProjectDescription = 4_000;
    public const int ProjectSkillNotes = 500;
    public const int SkillName = 100;
    public const int SkillCategory = 60;

    public const decimal MaxYears = 60m;
    public const decimal MaxMinimumYears = 40m;
    public const int MinProficiency = 1;
    public const int MaxProficiency = 4;
    public const int MinCertificationYear = 1970;

    public const int MaxEmployeeSkills = 50;
    public const int MaxCertifications = 20;
    public const int MaxProjectSkills = 40;
}
