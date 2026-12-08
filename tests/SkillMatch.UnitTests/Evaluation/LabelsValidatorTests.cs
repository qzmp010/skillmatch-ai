using SkillMatch.Core.Evaluation;

namespace SkillMatch.UnitTests.Evaluation;

public sealed class LabelsValidatorTests
{
    private static LabelRow Row(string status, int? grade, string? reviewedBy, DateTimeOffset? at, int? proposed = 2, string rationale = "r") =>
        new("synthetic-v1", Guid.NewGuid(), Guid.NewGuid(), LabelPool.Eligible, grade, proposed, rationale, status, "claude-code", reviewedBy, at, null);

    [Fact]
    public void Provisional_rows_must_not_claim_a_review()
    {
        Assert.Empty(LabelsValidator.ValidateRow(Row(LabelStatus.Provisional, null, null, null), "synthetic-v1"));
        Assert.NotEmpty(LabelsValidator.ValidateRow(Row(LabelStatus.Provisional, 2, null, null), "synthetic-v1"));
        Assert.NotEmpty(LabelsValidator.ValidateRow(Row(LabelStatus.Provisional, null, "Owner", null), "synthetic-v1"));
    }

    [Fact]
    public void Reviewed_rows_need_grade_reviewer_and_time()
    {
        Assert.Empty(LabelsValidator.ValidateRow(Row(LabelStatus.Reviewed, 1, "Owner", DateTimeOffset.UnixEpoch), "synthetic-v1"));
        Assert.NotEmpty(LabelsValidator.ValidateRow(Row(LabelStatus.Reviewed, null, "Owner", DateTimeOffset.UnixEpoch), "synthetic-v1"));
        Assert.NotEmpty(LabelsValidator.ValidateRow(Row(LabelStatus.Reviewed, 1, null, DateTimeOffset.UnixEpoch), "synthetic-v1"));
    }

    [Fact]
    public void Proposal_rationale_and_version_are_required()
    {
        Assert.NotEmpty(LabelsValidator.ValidateRow(Row(LabelStatus.Provisional, null, null, null, proposed: 4), "synthetic-v1"));
        Assert.NotEmpty(LabelsValidator.ValidateRow(Row(LabelStatus.Provisional, null, null, null, rationale: " "), "synthetic-v1"));
        Assert.NotEmpty(LabelsValidator.ValidateRow(Row(LabelStatus.Provisional, null, null, null), "synthetic-v2"));
        Assert.NotEmpty(LabelsValidator.ValidateRow(Row("approved", null, null, null), "synthetic-v1"));
    }
}
