using System.Security.Cryptography;
using SkillMatch.Core.Dataset;
using SkillMatch.Core.Evaluation;

namespace SkillMatch.Infrastructure.Evaluation;

/// <summary>
/// The versioned evaluation inputs, read from fixed paths relative to a repository root, with their file hashes.
/// Labels are only parsed and validated programmatically; nothing here prints grades (D86, O10).
/// </summary>
public sealed record EvaluationInputs(
    string Root,
    SyntheticDataset Dataset,
    SplitFile Split,
    LabelsFile Labels,
    IneligibleSampleFile Sample,
    string LabelsSha256,
    string SplitSha256,
    string SampleSha256)
{
    public const string SyntheticDirectory = "data/synthetic/v1";
    public const string SplitPath = "data/evaluation/v1/split.json";
    public const string LabelsPath = "data/evaluation/v1/labels.json";
    public const string SamplePath = "data/evaluation/v1/ineligible-sample.json";

    public static EvaluationInputs Load(string root)
    {
        ArgumentException.ThrowIfNullOrEmpty(root);
        var dataset = SyntheticDataset.Load(Path.Combine(root, SyntheticDirectory));
        var split = File.ReadAllBytes(Path.Combine(root, SplitPath));
        var labels = File.ReadAllBytes(Path.Combine(root, LabelsPath));
        var sample = File.ReadAllBytes(Path.Combine(root, SamplePath));
        return new EvaluationInputs(
            root,
            dataset,
            EvaluationJson.Deserialize<SplitFile>(System.Text.Encoding.UTF8.GetString(split)),
            EvaluationJson.Deserialize<LabelsFile>(System.Text.Encoding.UTF8.GetString(labels)),
            EvaluationJson.Deserialize<IneligibleSampleFile>(System.Text.Encoding.UTF8.GetString(sample)),
            Sha256(labels),
            Sha256(split),
            Sha256(sample));
    }

    public IReadOnlyList<Guid> DevProjectIds => Split.Dev.Select(e => e.Id).ToList();

    public IReadOnlyList<Guid> TestProjectIds => Split.Test.Select(e => e.Id).ToList();

    /// <summary>Label validation plus the formal requirement that every required row is reviewed with a grade.</summary>
    public IReadOnlyList<string> ReviewedLabelProblems() => ReviewedLabelProblems(requireCanonicalSize: true);

    /// <summary>Fixture variant (D87): only the evaluation target decides; production always requires the canonical size.</summary>
    internal IReadOnlyList<string> ReviewedLabelProblems(bool requireCanonicalSize)
    {
        var report = LabelsValidator.Validate(Labels, Dataset, Split, Sample, requireCanonicalSize);
        var problems = report.Problems.ToList();
        var unreviewed = Labels.Labels.Count(r => r.Status != LabelStatus.Reviewed || r.Grade is null);
        if (unreviewed > 0)
        {
            problems.Add($"{unreviewed} label rows are not reviewed with a grade.");
        }

        foreach (var c in report.Coverage.Where(c => c.EligibleReviewed != c.EligiblePool))
        {
            problems.Add($"Project {c.ProjectKey}: reviewed eligible coverage {c.EligibleReviewed}/{c.EligiblePool}.");
        }

        return problems;
    }

    public static string Sha256(byte[] bytes) => Convert.ToHexStringLower(SHA256.HashData(bytes));
}
