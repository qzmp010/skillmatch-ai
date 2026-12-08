using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace SkillMatch.Core.Evaluation;

// Versioned evaluation files under data/evaluation/v1/ (D15). These files, not DB tables, are the source of truth.

public sealed record SplitEntry(string Key, Guid Id);

/// <summary><c>split.json</c>: fixed development (5) and held-out test (10) project IDs.</summary>
public sealed record SplitFile(string DatasetVersion, IReadOnlyList<SplitEntry> Dev, IReadOnlyList<SplitEntry> Test);

public static class LabelPool
{
    public const string Eligible = "eligible";
    public const string IneligibleSample = "ineligible-sample";
}

public static class LabelStatus
{
    public const string Provisional = "provisional";
    public const string Reviewed = "reviewed";
}

/// <summary>
/// One relevance judgment (EVALUATION_PLAN format plus the approved <c>proposedGrade</c> and
/// <c>reviewerNotes</c>). <c>grade</c> stays null until the owner reviews; Claude's proposal and rationale
/// are kept unchanged in <c>proposedGrade</c>/<c>rationale</c>. A missing row means unjudged, never grade 0.
/// </summary>
public sealed record LabelRow(
    string DatasetVersion,
    Guid ProjectId,
    Guid EmployeeId,
    string Pool,
    int? Grade,
    int? ProposedGrade,
    string Rationale,
    string Status,
    string ProposedBy,
    string? ReviewedBy,
    DateTimeOffset? ReviewedAt,
    string? ReviewerNotes);

/// <summary><c>labels.json</c>.</summary>
public sealed record LabelsFile(
    string LabelFormat,
    string DatasetVersion,
    string DatasetSha256,
    string EligibilityVersion,
    IReadOnlyList<LabelRow> Labels)
{
    public const string CurrentFormat = "labels-v1";
}

public sealed record GateCounts(int MissingRequiredSkill, int ExperienceUnknown, int ExperienceBelowMinimum, int AvailabilityNotAvailable, int Archived);

public sealed record ProjectPoolSummary(
    string ProjectKey,
    Guid ProjectId,
    string Split,
    int EligibleCount,
    int IneligibleCount,
    GateCounts ExcludedByGate,
    IReadOnlyList<Guid> SampledIneligibleEmployeeIds);

/// <summary><c>ineligible-sample.json</c>: pool population counts and the fixed-seed ineligible sample.</summary>
public sealed record IneligibleSampleFile(
    string DatasetVersion,
    string DatasetSha256,
    string EligibilityVersion,
    string Seed,
    int SampleSizePerTestProject,
    string Method,
    IReadOnlyList<ProjectPoolSummary> Projects);

public static class EvaluationJson
{
    /// <summary>Stable, readable JSON for versioned files (camelCase, indented, unescaped punctuation).</summary>
    public static JsonSerializerOptions Options { get; } = new(JsonSerializerDefaults.Web)
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        DefaultIgnoreCondition = JsonIgnoreCondition.Never,
        UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    };

    public static string Serialize<T>(T value) => JsonSerializer.Serialize(value, Options).ReplaceLineEndings("\n") + "\n";

    public static T Deserialize<T>(string json) =>
        JsonSerializer.Deserialize<T>(json, Options) ?? throw new InvalidDataException("Empty JSON document.");
}
