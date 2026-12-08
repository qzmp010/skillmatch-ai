namespace SkillMatch.Core.Domain;

/// <summary>Employee availability values (DATABASE_SCHEMA). Stored and transmitted as these exact strings.</summary>
public static class Availability
{
    public const string Available = "Available";
    public const string Partial = "Partial";
    public const string Unavailable = "Unavailable";
    public const string Unknown = "Unknown";

    public static readonly IReadOnlyList<string> All = [Available, Partial, Unavailable, Unknown];
}

/// <summary>Project lifecycle status values.</summary>
public static class ProjectStatus
{
    public const string Draft = "Draft";
    public const string Active = "Active";
    public const string Completed = "Completed";

    public static readonly IReadOnlyList<string> All = [Draft, Active, Completed];
}

/// <summary>Project skill kind. A skill is either Required or Preferred for a project, never both.</summary>
public static class SkillKind
{
    public const string Required = "Required";
    public const string Preferred = "Preferred";

    public static readonly IReadOnlyList<string> All = [Required, Preferred];
}

/// <summary>How an employee skill was confirmed. SM-02 only creates <see cref="Manual"/>.</summary>
public static class SkillSource
{
    public const string Manual = "manual";
    public const string AiConfirmed = "ai_confirmed";

    public static readonly IReadOnlyList<string> All = [Manual, AiConfirmed];
}
