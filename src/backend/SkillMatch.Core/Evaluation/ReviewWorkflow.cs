using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using SkillMatch.Core.Dataset;
using SkillMatch.Core.Matching;

namespace SkillMatch.Core.Evaluation;

public sealed record ReviewImportResult(
    IReadOnlyList<string> Errors,
    LabelsFile? Updated,
    int Rows,
    int Reviewed,
    int Pending,
    int Changed,
    int Unchanged,
    int OwnerDiffersFromProposal)
{
    public bool Success => Errors.Count == 0;
}

/// <summary>
/// Human relevance review exports and import (amended SM-02 plan A1/A3).
/// <list type="bullet">
/// <item>The independent-review CSV is blind: it has project/employee context, eligibility status and blank
/// owner columns, but no proposedGrade, AI rationale, scores or positions.</item>
/// <item>The comparison CSV (proposed vs owner grades) is meant for use only after review.</item>
/// <item>Import validates the whole file (export format, dataset hash, label set id, every immutable column,
/// keys, owner values) before producing any change. Unchanged rows keep their review timestamp.</item>
/// </list>
/// </summary>
public static class ReviewWorkflow
{
    public const string ExportFormat = "review-export-v1";
    public const string ComparisonFormat = "review-comparison-v1";
    public const int MaxReviewerLength = 120;

    public static readonly IReadOnlyList<string> ReviewColumns =
    [
        "exportFormat", "datasetVersion", "datasetSha256", "labelSetId",
        "projectId", "projectName", "split", "requiredSkills", "preferredSkills", "minimumYears", "availabilityRequired", "projectDescription",
        "employeeId", "displayName", "title", "totalYears", "availability", "confirmedSkills", "certifications", "summary", "experienceText",
        "eligibility", "eligibilityNotes",
        "ownerGrade", "reviewStatus", "reviewerNotes",
    ];

    private static readonly string[] OwnerColumns = ["ownerGrade", "reviewStatus", "reviewerNotes"];
    private static readonly HashSet<string> NumericColumns = new(StringComparer.Ordinal) { "minimumYears", "totalYears" };

    public static readonly IReadOnlyList<string> ComparisonColumns =
    [
        "exportFormat", "projectId", "projectName", "employeeId", "displayName", "eligibility",
        "reviewStatus", "ownerGrade", "proposedGrade", "disagreement", "rationale", "reviewerNotes", "reviewedBy", "reviewedAt",
    ];

    public static string LabelSetId(LabelsFile labels)
    {
        ArgumentNullException.ThrowIfNull(labels);
        var sb = new StringBuilder();
        sb.Append(labels.DatasetSha256).Append('\n').Append(labels.EligibilityVersion).Append('\n');
        foreach (var line in labels.Labels.Select(l => $"{l.ProjectId}|{l.EmployeeId}|{l.Pool}").Order(StringComparer.Ordinal))
        {
            sb.Append(line).Append('\n');
        }

        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }

    /// <summary>Rows of the independent-review CSV (header first). Reviewed rows are pre-filled with the owner's values.</summary>
    public static List<string[]> BuildReviewRows(SyntheticDataset dataset, SplitFile split, LabelsFile labels)
    {
        ArgumentNullException.ThrowIfNull(dataset);
        ArgumentNullException.ThrowIfNull(split);
        ArgumentNullException.ThrowIfNull(labels);
        var setId = LabelSetId(labels);
        var pools = LabelPools.Compute(dataset, split).ToDictionary(p => p.Project.Id);
        var employees = dataset.Employees.ToDictionary(e => e.Id);
        var rows = new List<string[]> { ReviewColumns.ToArray() };
        foreach (var label in Ordered(labels.Labels, split))
        {
            var project = pools.TryGetValue(label.ProjectId, out var pool) ? pool.Project : null;
            employees.TryGetValue(label.EmployeeId, out var employee);
            if (project is null || employee is null)
            {
                throw new InvalidDataException($"Label {label.ProjectId}/{label.EmployeeId} does not refer to dataset records.");
            }

            var result = pool!.Eligible.Concat(pool.Ineligible).First(r => r.EmployeeId == employee.Id);
            var reviewed = label.Status == LabelStatus.Reviewed;
            rows.Add(
            [
                ExportFormat, dataset.Version, dataset.Sha256, setId,
                project.Id.ToString(), project.Name, pool.Split,
                SkillNames(dataset, project.Required), SkillNames(dataset, project.Preferred),
                Num(project.MinimumYears) ?? "none", project.AvailabilityRequired ? "yes" : "no", project.Description,
                employee.Id.ToString(), employee.DisplayName, employee.Title, Num(employee.TotalYears) ?? "unknown", employee.Availability,
                EmployeeSkills(dataset, employee), Certifications(employee), employee.Summary, employee.ExperienceText,
                label.Pool, EligibilityNotes(dataset, result),
                reviewed ? label.Grade!.Value.ToString(CultureInfo.InvariantCulture) : string.Empty,
                reviewed ? "reviewed" : "pending",
                label.ReviewerNotes ?? string.Empty,
            ]);
        }

        return rows.Select(r => r.Select(Guard).ToArray()).ToList();
    }

    /// <summary>Rows of the post-review comparison CSV (header first).</summary>
    public static List<string[]> BuildComparisonRows(SyntheticDataset dataset, SplitFile split, LabelsFile labels)
    {
        ArgumentNullException.ThrowIfNull(dataset);
        ArgumentNullException.ThrowIfNull(split);
        ArgumentNullException.ThrowIfNull(labels);
        var projects = dataset.Projects.ToDictionary(p => p.Id);
        var employees = dataset.Employees.ToDictionary(e => e.Id);
        var rows = new List<string[]> { ComparisonColumns.ToArray() };
        foreach (var l in Ordered(labels.Labels, split))
        {
            var reviewed = l.Status == LabelStatus.Reviewed;
            rows.Add(
            [
                ComparisonFormat, l.ProjectId.ToString(), projects[l.ProjectId].Name, l.EmployeeId.ToString(), employees[l.EmployeeId].DisplayName, l.Pool,
                reviewed ? "reviewed" : "pending",
                reviewed ? l.Grade!.Value.ToString(CultureInfo.InvariantCulture) : string.Empty,
                l.ProposedGrade?.ToString(CultureInfo.InvariantCulture) ?? string.Empty,
                reviewed && l.ProposedGrade is { } p ? (l.Grade!.Value - p).ToString("+0;-0;0", CultureInfo.InvariantCulture) : string.Empty,
                l.Rationale, l.ReviewerNotes ?? string.Empty, l.ReviewedBy ?? string.Empty,
                l.ReviewedAt?.ToString("O", CultureInfo.InvariantCulture) ?? string.Empty,
            ]);
        }

        // The signed integer disagreement column is generated (never user text), so it is left unguarded.
        var disagreement = ComparisonColumns.ToList().IndexOf("disagreement");
        return rows.Select(r => r.Select((c, i) => i == disagreement ? c : Guard(c)).ToArray()).ToList();
    }

    public static ReviewImportResult Import(string csvText, SyntheticDataset dataset, SplitFile split, LabelsFile labels, string reviewer, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(labels);
        var errors = new List<string>();
        if (string.IsNullOrWhiteSpace(reviewer) || reviewer.Trim().Length > MaxReviewerLength)
        {
            errors.Add($"--reviewer is required (1–{MaxReviewerLength} characters).");
        }

        List<string[]> actual;
        try
        {
            actual = Csv.Read(csvText);
        }
        catch (FormatException ex)
        {
            return Fail([$"CSV could not be parsed: {ex.Message}"]);
        }

        if (actual.Count == 0 || !actual[0].Select(h => h.Trim()).SequenceEqual(ReviewColumns))
        {
            return Fail(["Header does not match the independent-review export (review-export-v1). Re-export with `labels export-review`."]);
        }

        List<string[]> expected;
        try
        {
            expected = BuildReviewRows(dataset, split, labels);
        }
        catch (InvalidDataException ex)
        {
            return Fail([ex.Message]);
        }

        var col = ReviewColumns.Select((name, i) => (name, i)).ToDictionary(x => x.name, x => x.i);
        var expectedByKey = expected.Skip(1).ToDictionary(r => (Unguard(r[col["projectId"]]), Unguard(r[col["employeeId"]])));
        var labelsByKey = labels.Labels.ToDictionary(l => (l.ProjectId.ToString(), l.EmployeeId.ToString()));
        var decisions = new Dictionary<(string, string), (bool Reviewed, int? Grade, string? Notes)>();

        for (var r = 1; r < actual.Count; r++)
        {
            var row = actual[r];
            var line = $"row {r + 1}";
            if (row.Length == 1 && string.IsNullOrWhiteSpace(row[0]))
            {
                continue;
            }

            if (row.Length != ReviewColumns.Count)
            {
                errors.Add($"{line}: expected {ReviewColumns.Count} columns, found {row.Length}.");
                continue;
            }

            var key = (Norm(row[col["projectId"]]), Norm(row[col["employeeId"]]));
            if (!expectedByKey.TryGetValue(key, out var exp))
            {
                errors.Add($"{line}: project/employee pair {key.Item1}/{key.Item2} is not in labels.json.");
                continue;
            }

            if (decisions.ContainsKey(key))
            {
                errors.Add($"{line}: duplicate project/employee pair {key.Item1}/{key.Item2}.");
                continue;
            }

            var mismatched = ReviewColumns.Where(c => !OwnerColumns.Contains(c) && !CellEquals(c, exp[col[c]], row[col[c]])).ToList();
            if (mismatched.Count > 0)
            {
                var stale = mismatched.Any(c => c is "exportFormat" or "datasetVersion" or "datasetSha256" or "labelSetId");
                errors.Add(stale
                    ? $"{line}: export metadata ({string.Join(", ", mismatched)}) does not match the current labels/dataset. The CSV is stale; re-export."
                    : $"{line}: read-only columns were changed: {string.Join(", ", mismatched)}. Only ownerGrade, reviewStatus and reviewerNotes may be edited.");
                continue;
            }

            var status = Norm(row[col["reviewStatus"]]).ToLowerInvariant();
            var gradeText = Norm(row[col["ownerGrade"]]);
            var notes = Unguard(row[col["reviewerNotes"]]).ReplaceLineEndings("\n").Trim();
            int? grade = null;
            if (gradeText.Length > 0)
            {
                if (decimal.TryParse(gradeText, NumberStyles.Number, CultureInfo.InvariantCulture, out var g) && g == decimal.Truncate(g) && g is >= 0 and <= 3)
                {
                    grade = (int)g;
                }
                else
                {
                    errors.Add($"{line}: ownerGrade '{gradeText}' must be 0, 1, 2 or 3.");
                    continue;
                }
            }

            if (notes.Length > LabelsValidator.MaxReviewerNotes)
            {
                errors.Add($"{line}: reviewerNotes exceeds {LabelsValidator.MaxReviewerNotes} characters.");
                continue;
            }

            var existing = labelsByKey[key];
            switch (status)
            {
                case "reviewed" when grade is null:
                    errors.Add($"{line}: reviewStatus is 'reviewed' but ownerGrade is blank.");
                    continue;
                case "reviewed":
                    decisions[key] = (true, grade, notes.Length == 0 ? null : notes);
                    break;
                case "pending" or "":
                    if (grade is not null)
                    {
                        errors.Add($"{line}: ownerGrade is set but reviewStatus is not 'reviewed'. Set reviewStatus to 'reviewed' or clear the grade.");
                        continue;
                    }

                    if (existing.Status == LabelStatus.Reviewed)
                    {
                        errors.Add($"{line}: this label is already reviewed in labels.json; un-reviewing is not supported.");
                        continue;
                    }

                    decisions[key] = (false, null, notes.Length == 0 ? null : notes);
                    break;
                default:
                    errors.Add($"{line}: reviewStatus '{status}' must be 'pending' or 'reviewed'.");
                    continue;
            }
        }

        var missing = expectedByKey.Keys.Where(k => !decisions.ContainsKey(k)).ToList();
        if (missing.Count > 0 && errors.Count == 0)
        {
            errors.Add($"{missing.Count} label rows are missing from the CSV, e.g. {string.Join(", ", missing.Take(3).Select(m => $"{m.Item1}/{m.Item2}"))}. Import the complete export.");
        }

        if (errors.Count > 0)
        {
            return Fail(errors);
        }

        var who = reviewer.Trim();
        int changed = 0, unchanged = 0, reviewedCount = 0, pending = 0, differs = 0;
        var updated = labels.Labels.Select(l =>
        {
            var d = decisions[(l.ProjectId.ToString(), l.EmployeeId.ToString())];
            LabelRow result;
            if (d.Reviewed)
            {
                var same = l.Status == LabelStatus.Reviewed && l.Grade == d.Grade && l.ReviewerNotes == d.Notes;
                result = same ? l : l with { Status = LabelStatus.Reviewed, Grade = d.Grade, ReviewerNotes = d.Notes, ReviewedBy = who, ReviewedAt = now };
            }
            else
            {
                result = l.ReviewerNotes == d.Notes ? l : l with { ReviewerNotes = d.Notes };
            }

            if (ReferenceEquals(result, l))
            {
                unchanged++;
            }
            else
            {
                changed++;
            }

            if (result.Status == LabelStatus.Reviewed)
            {
                reviewedCount++;
                if (result.Grade != result.ProposedGrade)
                {
                    differs++;
                }
            }
            else
            {
                pending++;
            }

            return result;
        }).ToList();

        return new ReviewImportResult([], labels with { Labels = updated }, updated.Count, reviewedCount, pending, changed, unchanged, differs);

        ReviewImportResult Fail(IReadOnlyList<string> errs) =>
            new(errs.Concat(errors).Distinct().ToList(), null, 0, 0, 0, 0, 0, 0);
    }

    /// <summary>Spreadsheet formula-injection guard: cells starting with = + - @ (or tab/CR) get a leading apostrophe.</summary>
    public static string Guard(string value) =>
        value.Length > 0 && value[0] is '=' or '+' or '-' or '@' or '\t' or '\r' ? "'" + value : value;

    public static string Unguard(string value) =>
        value.Length > 1 && value[0] == '\'' && value[1] is '=' or '+' or '-' or '@' or '\t' or '\r' ? value[1..] : value;

    private static IEnumerable<LabelRow> Ordered(IEnumerable<LabelRow> labels, SplitFile split)
    {
        var order = split.Test.Select((t, i) => (t.Id, i)).Concat(split.Dev.Select((d, i) => (d.Id, i: i + 100))).ToDictionary(x => x.Id, x => x.i);
        return labels
            .OrderBy(l => order.TryGetValue(l.ProjectId, out var i) ? i : int.MaxValue)
            .ThenBy(l => Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes($"{l.ProjectId}|{l.EmployeeId}"))), StringComparer.Ordinal);
    }

    // Spreadsheet round trips can drop the guard apostrophe, change line endings, pad cells or reformat
    // numbers/booleans; compare tolerant of exactly those changes and nothing else.
    private static bool CellEquals(string column, string expected, string actual)
    {
        var e = Norm(expected);
        var a = Norm(actual);
        if (NumericColumns.Contains(column)
            && decimal.TryParse(e, NumberStyles.Number, CultureInfo.InvariantCulture, out var de)
            && decimal.TryParse(a, NumberStyles.Number, CultureInfo.InvariantCulture, out var da))
        {
            return de == da;
        }

        return string.Equals(e, a, StringComparison.Ordinal);
    }

    private static string Norm(string value) => Unguard(value.Trim()).ReplaceLineEndings("\n").Trim();

    private static string? Num(decimal? value) => RecordFingerprint.Dec(value);

    private static string SkillNames(SyntheticDataset dataset, IEnumerable<string> keys) =>
        string.Join("; ", keys.Select(k => dataset.TryGetSkill(k, out var s) ? s.Name : k).Order(StringComparer.Ordinal));

    private static string EmployeeSkills(SyntheticDataset dataset, DatasetEmployee e) =>
        string.Join("; ", e.Skills
            .Select(s =>
            {
                var name = dataset.TryGetSkill(s.Skill, out var skill) ? skill.Name : s.Skill;
                var details = new List<string>();
                if (s.Proficiency is { } p)
                {
                    details.Add($"proficiency {p}/4");
                }

                if (s.Years is { } y)
                {
                    details.Add($"{Num(y)} yrs");
                }

                return details.Count > 0 ? $"{name} ({string.Join(", ", details)})" : name;
            })
            .Order(StringComparer.Ordinal));

    private static string Certifications(DatasetEmployee e) =>
        string.Join("; ", (e.Certifications ?? []).Select(c =>
            c.Name + (c.Issuer is null ? string.Empty : $" — {c.Issuer}") + (c.Year is null ? string.Empty : $" ({c.Year})")));

    private static string EligibilityNotes(SyntheticDataset dataset, EligibilityResult result)
    {
        if (result.IsEligible)
        {
            return "passes all eligibility-v1 gates";
        }

        var notes = new List<string>();
        if (result.FailedGates.HasFlag(EligibilityGate.MissingRequiredSkill))
        {
            notes.Add("missing required: " + string.Join(", ", result.MissingRequiredSkillIds.Select(id => dataset.SkillById(id).Name).Order(StringComparer.Ordinal)));
        }

        if (result.FailedGates.HasFlag(EligibilityGate.ExperienceUnknown))
        {
            notes.Add("total years unknown");
        }

        if (result.FailedGates.HasFlag(EligibilityGate.ExperienceBelowMinimum))
        {
            notes.Add("below minimum years");
        }

        if (result.FailedGates.HasFlag(EligibilityGate.AvailabilityNotAvailable))
        {
            notes.Add("not Available");
        }

        if (result.FailedGates.HasFlag(EligibilityGate.Archived))
        {
            notes.Add("archived");
        }

        return string.Join("; ", notes);
    }
}
