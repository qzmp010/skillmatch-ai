using SkillMatch.Core.Evaluation;

namespace SkillMatch.UnitTests.Evaluation;

public sealed class ReviewWorkflowTests
{
    private static readonly DateTimeOffset T1 = new(2026, 12, 9, 10, 0, 0, TimeSpan.Zero);
    private static readonly DateTimeOffset T2 = new(2026, 12, 10, 10, 0, 0, TimeSpan.Zero);

    private readonly SkillMatch.Core.Dataset.SyntheticDataset _dataset = EvaluationFixture.Dataset();
    private readonly SplitFile _split = EvaluationFixture.Split();
    private readonly LabelsFile _labels;

    public ReviewWorkflowTests() => _labels = EvaluationFixture.Labels(_dataset, _split).Labels;

    private List<string[]> Export(LabelsFile? labels = null) => ReviewWorkflow.BuildReviewRows(_dataset, _split, labels ?? _labels);

    private static int Col(string name) => ReviewWorkflow.ReviewColumns.ToList().IndexOf(name);

    private static string ToCsv(List<string[]> rows) => "﻿" + Csv.Write(rows);

    private static List<string[]> ReviewAll(List<string[]> rows, Func<int, string> grade, string notes = "")
    {
        for (var i = 1; i < rows.Count; i++)
        {
            rows[i][Col("ownerGrade")] = grade(i);
            rows[i][Col("reviewStatus")] = "reviewed";
            rows[i][Col("reviewerNotes")] = notes;
        }

        return rows;
    }

    private ReviewImportResult Import(List<string[]> rows, LabelsFile? labels = null, DateTimeOffset? now = null) =>
        ReviewWorkflow.Import(ToCsv(rows), _dataset, _split, labels ?? _labels, "Owner", now ?? T1);

    [Fact]
    public void Independent_review_export_is_blind_to_proposals_scores_and_positions()
    {
        var rows = Export();
        var header = rows[0];
        Assert.DoesNotContain(header, h => h.Contains("proposed", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(header, h => h.Contains("rationale", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(header, h => h.Contains("score", StringComparison.OrdinalIgnoreCase) || h.Contains("rank", StringComparison.OrdinalIgnoreCase));
        Assert.DoesNotContain(rows.Skip(1), r => r.Any(c => c.Contains("AI rationale text", StringComparison.Ordinal)));
        Assert.Equal(_labels.Labels.Count, rows.Count - 1);
        Assert.All(rows.Skip(1), r => Assert.Equal("pending", r[Col("reviewStatus")]));
        Assert.All(rows.Skip(1), r => Assert.Equal(string.Empty, r[Col("ownerGrade")]));
    }

    [Fact]
    public void Export_order_is_deterministic_and_grouped_by_split_order()
    {
        var a = Export();
        var b = ReviewWorkflow.BuildReviewRows(_dataset, _split, _labels with { Labels = _labels.Labels.Reverse().ToList() });
        Assert.Equal(a.Select(r => string.Join('|', r)), b.Select(r => string.Join('|', r)));
        var projects = a.Skip(1).Select(r => r[Col("projectId")]).ToList();
        var blocks = projects.Where((p, i) => i == 0 || projects[i - 1] != p).ToList();
        Assert.Equal(projects.Distinct().Count(), blocks.Count); // each project's rows are contiguous
        Assert.Equal(_split.Test.Select(t => t.Id.ToString()), blocks);
    }

    [Fact]
    public void Formula_like_cells_are_guarded_in_export()
    {
        var row = Export()[1];
        Assert.StartsWith("'=", row[Col("summary")], StringComparison.Ordinal);
    }

    [Fact]
    public void Untouched_export_imports_with_no_changes()
    {
        var result = Import(Export());
        Assert.True(result.Success, string.Join("\n", result.Errors));
        Assert.Equal(0, result.Changed);
        Assert.Equal(_labels.Labels.Count, result.Pending);
    }

    [Fact]
    public void Reviewed_rows_update_grade_status_reviewer_and_timestamp_but_keep_proposal()
    {
        var result = Import(ReviewAll(Export(), i => i % 2 == 0 ? "3" : "2", "checked"));
        Assert.True(result.Success, string.Join("\n", result.Errors));
        Assert.Equal(_labels.Labels.Count, result.Reviewed);
        Assert.All(result.Updated!.Labels, l =>
        {
            Assert.Equal(LabelStatus.Reviewed, l.Status);
            Assert.Equal("Owner", l.ReviewedBy);
            Assert.Equal(T1, l.ReviewedAt);
            Assert.Equal("checked", l.ReviewerNotes);
            Assert.Equal(2, l.ProposedGrade);
            Assert.Equal("AI rationale text", l.Rationale);
            Assert.InRange(l.Grade!.Value, 2, 3);
        });
        Assert.True(result.OwnerDiffersFromProposal > 0);
    }

    [Fact]
    public void Reimporting_identical_review_changes_nothing_including_timestamps()
    {
        var first = Import(ReviewAll(Export(), _ => "1", "note")).Updated!;
        var reexport = Export(first);
        Assert.All(reexport.Skip(1), r => Assert.Equal("reviewed", r[Col("reviewStatus")]));
        var second = Import(reexport, first, T2);
        Assert.True(second.Success, string.Join("\n", second.Errors));
        Assert.Equal(0, second.Changed);
        Assert.Equal(EvaluationJson.Serialize(first), EvaluationJson.Serialize(second.Updated!));
        Assert.All(second.Updated!.Labels, l => Assert.Equal(T1, l.ReviewedAt));
    }

    [Fact]
    public void Changing_one_grade_later_updates_only_that_row()
    {
        var first = Import(ReviewAll(Export(), _ => "1")).Updated!;
        var rows = Export(first);
        rows[1][Col("ownerGrade")] = "3";
        var second = Import(rows, first, T2);
        Assert.True(second.Success, string.Join("\n", second.Errors));
        Assert.Equal(1, second.Changed);
        Assert.Single(second.Updated!.Labels, l => l.ReviewedAt == T2 && l.Grade == 3);
    }

    [Fact]
    public void Partial_review_keeps_pending_rows_provisional()
    {
        var rows = Export();
        rows[1][Col("ownerGrade")] = "0";
        rows[1][Col("reviewStatus")] = "reviewed";
        var result = Import(rows);
        Assert.True(result.Success, string.Join("\n", result.Errors));
        Assert.Equal(1, result.Reviewed);
        Assert.Equal(_labels.Labels.Count - 1, result.Updated!.Labels.Count(l => l.Status == LabelStatus.Provisional && l.Grade == null));
    }

    [Theory]
    [InlineData("4")]
    [InlineData("-1")]
    [InlineData("two")]
    [InlineData("1.5")]
    public void Invalid_owner_grade_is_rejected(string grade)
    {
        var rows = Export();
        rows[1][Col("ownerGrade")] = grade;
        rows[1][Col("reviewStatus")] = "reviewed";
        var result = Import(rows);
        Assert.False(result.Success);
        Assert.Null(result.Updated);
    }

    [Fact]
    public void Reviewed_without_grade_and_pending_with_grade_are_rejected()
    {
        var rows = Export();
        rows[1][Col("reviewStatus")] = "reviewed";
        rows[2][Col("ownerGrade")] = "2";
        var result = Import(rows);
        Assert.False(result.Success);
        Assert.Equal(2, result.Errors.Count);
    }

    [Fact]
    public void Unknown_status_is_rejected()
    {
        var rows = Export();
        rows[1][Col("reviewStatus")] = "done";
        Assert.False(Import(rows).Success);
    }

    [Fact]
    public void Unreviewing_an_already_reviewed_label_is_rejected()
    {
        var first = Import(ReviewAll(Export(), _ => "2")).Updated!;
        var rows = Export(first);
        rows[1][Col("ownerGrade")] = string.Empty;
        rows[1][Col("reviewStatus")] = "pending";
        var result = Import(rows, first);
        Assert.False(result.Success);
        Assert.Contains(result.Errors, e => e.Contains("un-reviewing", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("displayName")]
    [InlineData("experienceText")]
    [InlineData("requiredSkills")]
    [InlineData("eligibility")]
    [InlineData("split")]
    [InlineData("availability")]
    [InlineData("projectDescription")]
    public void Edited_immutable_context_column_is_rejected(string column)
    {
        var rows = Export();
        rows[1][Col(column)] += " (edited)";
        var result = Import(rows);
        Assert.False(result.Success);
        Assert.Contains(result.Errors, e => e.Contains(column, StringComparison.Ordinal));
    }

    [Fact]
    public void Stale_export_from_an_older_dataset_is_rejected()
    {
        var oldRows = ReviewWorkflow.BuildReviewRows(_dataset, _split, _labels);
        var changedDataset = EvaluationFixture.Dataset(experienceSuffix: " Updated.");
        var currentLabels = EvaluationFixture.Labels(changedDataset, _split).Labels;
        var result = ReviewWorkflow.Import(ToCsv(oldRows), changedDataset, _split, currentLabels, "Owner", T1);
        Assert.False(result.Success);
        Assert.Contains(result.Errors, e => e.Contains("stale", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void Changed_label_set_is_rejected_as_stale()
    {
        var rows = Export();
        var fewer = _labels with { Labels = _labels.Labels.Skip(1).ToList() };
        var result = ReviewWorkflow.Import(ToCsv(rows), _dataset, _split, fewer, "Owner", T1);
        Assert.False(result.Success);
    }

    [Fact]
    public void Duplicate_and_missing_rows_are_rejected()
    {
        var rows = Export();
        rows[2] = rows[1].ToArray();
        Assert.False(Import(rows).Success);

        var missing = Export();
        missing.RemoveAt(1);
        var result = Import(missing);
        Assert.False(result.Success);
        Assert.Contains(result.Errors, e => e.Contains("missing", StringComparison.Ordinal));
    }

    [Fact]
    public void Wrong_header_is_rejected()
    {
        var rows = Export();
        rows[0] = rows[0].Append("proposedGrade").ToArray();
        Assert.False(Import(rows).Success);
    }

    [Fact]
    public void Missing_reviewer_is_rejected() =>
        Assert.False(ReviewWorkflow.Import(ToCsv(Export()), _dataset, _split, _labels, " ", T1).Success);

    [Fact]
    public void Spreadsheet_round_trip_changes_are_tolerated()
    {
        // Typical spreadsheet re-save: guard apostrophes dropped, CRLF inside cells, "2.0" style numbers.
        var rows = ReviewAll(Export(), _ => "2.0");
        foreach (var row in rows.Skip(1))
        {
            for (var c = 0; c < row.Length; c++)
            {
                row[c] = ReviewWorkflow.Unguard(row[c]).Replace("\n", "\r\n", StringComparison.Ordinal);
            }
        }

        var result = Import(rows);
        Assert.True(result.Success, string.Join("\n", result.Errors));
        Assert.All(result.Updated!.Labels, l => Assert.Equal(2, l.Grade));
    }

    [Fact]
    public void Comparison_export_shows_disagreement_only_for_reviewed_rows()
    {
        var reviewed = Import(ReviewAll(Export(), _ => "3")).Updated!;
        var rows = ReviewWorkflow.BuildComparisonRows(_dataset, _split, reviewed);
        var col = ReviewWorkflow.ComparisonColumns.ToList();
        Assert.All(rows.Skip(1), r => Assert.Equal("+1", r[col.IndexOf("disagreement")]));
        Assert.All(rows.Skip(1), r => Assert.Equal("AI rationale text", r[col.IndexOf("rationale")]));

        var pending = ReviewWorkflow.BuildComparisonRows(_dataset, _split, _labels);
        Assert.All(pending.Skip(1), r => Assert.Equal(string.Empty, r[col.IndexOf("disagreement")]));
    }
}
