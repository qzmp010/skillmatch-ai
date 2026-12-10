using System.Text.Json;
using SkillMatch.Core.Evaluation;

namespace SkillMatch.Infrastructure.Evaluation;

/// <summary>
/// File-based evaluation results (D15, D89). Formal and reproduction runs go to <c>artifacts/evaluation/&lt;run-id&gt;/</c>
/// (committed after review); development runs go to <c>artifacts/evaluation/dev/&lt;run-id&gt;/</c> (gitignored).
/// A run folder is published atomically (staging folder, then rename) and never overwritten.
/// </summary>
public static class EvaluationArtifacts
{
    public const string RootRelative = "artifacts/evaluation";
    public const string DevelopmentFolder = "dev";
    public const string ExtractionSmokeFile = "extraction-smoke-sm05.json";

    public static string RunFolder(string repositoryRoot, string runId, string kind) =>
        kind == EvaluationProtocol.KindDevelopment
            ? Path.Combine(repositoryRoot, RootRelative, DevelopmentFolder, runId)
            : Path.Combine(repositoryRoot, RootRelative, runId);

    /// <summary>Writes every file into a staging folder next to the target, then renames it. Refuses an existing run folder.</summary>
    public static string Publish(string repositoryRoot, EvaluationRunResult result)
    {
        ArgumentNullException.ThrowIfNull(result);
        var summary = result.Summary;
        if (!EvaluationProtocol.RunIdPattern().IsMatch(summary.RunId))
        {
            throw new EvaluationSafetyException($"Invalid run ID '{summary.RunId}'.");
        }

        var target = RunFolder(repositoryRoot, summary.RunId, summary.Kind);
        if (Directory.Exists(target) || File.Exists(target))
        {
            throw new EvaluationSafetyException($"Run folder {summary.RunId} already exists; evaluation runs are never overwritten.");
        }

        var parent = Path.GetDirectoryName(target)!;
        Directory.CreateDirectory(parent);
        var staging = Path.Combine(parent, $".staging-{Guid.NewGuid():N}");
        Directory.CreateDirectory(staging);
        try
        {
            Write(staging, "summary.json", EvaluationJson.Serialize(summary));
            Write(staging, "run.log", string.Join('\n', result.Log) + "\n");
            if (result.RankingsCsv is not null)
            {
                Write(staging, "rankings.csv", result.RankingsCsv);
            }

            if (result.MetricsCsv is not null)
            {
                Write(staging, "metrics.csv", result.MetricsCsv);
            }

            if (result.LatencyCsv is not null)
            {
                Write(staging, "latency.csv", result.LatencyCsv);
            }

            Directory.Move(staging, target);
            return target;
        }
        finally
        {
            if (Directory.Exists(staging))
            {
                Directory.Delete(staging, recursive: true);
            }
        }
    }

    private static void Write(string folder, string name, string content) =>
        File.WriteAllText(Path.Combine(folder, name), content, new System.Text.UTF8Encoding(false));
}

/// <summary>One entry of <c>GET /api/evaluations</c>.</summary>
public sealed record EvaluationRunListItem(
    string RunId,
    string Kind,
    string Split,
    string Status,
    DateTimeOffset StartedAt,
    DateTimeOffset FinishedAt,
    string? ImplementationCommit,
    string? FreezeCommit,
    string? ManifestSha256,
    int? PrimaryProjects);

/// <summary>The recorded SM-05 extraction smoke test (separate from the ranking experiment; D90).</summary>
public sealed record ExtractionSmokeRecord(
    string Source,
    string Model,
    int AgentRequests,
    int SuccessfulRequests,
    int FailedRequests,
    decimal KnownEstimatedUsd,
    string UnknownCostNote,
    string PricingSource,
    string PricingAsOf,
    IReadOnlyList<string> Notes);

/// <summary>
/// Read-only access to persisted run artifacts for the API (D15, D89, D92). Run IDs must match the strict pattern, so no path
/// traversal is possible; symbolic links (folders or files) are never followed; malformed or inconsistent summaries are
/// skipped (never repaired or invented).
/// </summary>
public sealed class EvaluationResultsReader
{
    private readonly string repositoryRoot;

    public EvaluationResultsReader(string repositoryRoot)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(repositoryRoot);
        if (!Path.IsPathFullyQualified(repositoryRoot) || !Directory.Exists(repositoryRoot))
        {
            throw new ArgumentException("The evaluation results root must be an existing absolute directory.", nameof(repositoryRoot));
        }

        this.repositoryRoot = Path.GetFullPath(repositoryRoot);
    }

    public IReadOnlyList<EvaluationRunListItem> List()
    {
        var items = new List<EvaluationRunListItem>();
        foreach (var (folder, _) in Folders())
        {
            if (TryRead(folder, Path.GetFileName(folder)) is { } s)
            {
                items.Add(new EvaluationRunListItem(s.RunId, s.Kind, s.Split, s.Status, s.StartedAt, s.FinishedAt,
                    s.Identity.ImplementationCommit, s.Identity.FreezeCommit, s.Identity.ManifestSha256, s.Aggregate?.PrimaryProjects));
            }
        }

        return items.OrderByDescending(i => i.StartedAt).ThenBy(i => i.RunId, StringComparer.Ordinal).ToList();
    }

    public EvaluationSummary? Get(string runId)
    {
        if (string.IsNullOrEmpty(runId) || !EvaluationProtocol.RunIdPattern().IsMatch(runId))
        {
            return null;
        }

        foreach (var (folder, _) in Folders())
        {
            if (Path.GetFileName(folder) == runId)
            {
                return TryRead(folder, runId);
            }
        }

        return null;
    }

    public ExtractionSmokeRecord? ExtractionSmoke()
    {
        var path = Path.Combine(repositoryRoot, EvaluationArtifacts.RootRelative, EvaluationArtifacts.ExtractionSmokeFile);
        if (!File.Exists(path) || IsLink(path) || IsLink(Path.GetDirectoryName(path)!))
        {
            return null;
        }

        try
        {
            return EvaluationJson.Deserialize<ExtractionSmokeRecord>(File.ReadAllText(path));
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private IEnumerable<(string Folder, bool Development)> Folders()
    {
        var root = Path.Combine(repositoryRoot, EvaluationArtifacts.RootRelative);
        foreach (var (dir, dev) in new[] { (root, false), (Path.Combine(root, EvaluationArtifacts.DevelopmentFolder), true) })
        {
            if (!Directory.Exists(dir) || IsLink(dir))
            {
                continue;
            }

            foreach (var folder in Directory.EnumerateDirectories(dir).Where(f => EvaluationProtocol.RunIdPattern().IsMatch(Path.GetFileName(f)) && !IsLink(f)))
            {
                yield return (folder, dev);
            }
        }
    }

    private static bool IsLink(string path) =>
        (File.Exists(path) ? new FileInfo(path).LinkTarget : new DirectoryInfo(path).LinkTarget) is not null;

    private static EvaluationSummary? TryRead(string folder, string runId)
    {
        var path = Path.Combine(folder, "summary.json");
        if (!File.Exists(path) || IsLink(path))
        {
            return null;
        }

        try
        {
            var s = EvaluationJson.Deserialize<EvaluationSummary>(File.ReadAllText(path));
            var devFolder = Path.GetFileName(Path.GetDirectoryName(folder)) == EvaluationArtifacts.DevelopmentFolder;
            var consistent = s.Format == EvaluationSummary.CurrentFormat && s.RunId == runId
                && (s.Kind == EvaluationProtocol.KindDevelopment) == devFolder
                && s.Status is EvaluationProtocol.StatusCompleted or EvaluationProtocol.StatusFailed
                && (s.Status == EvaluationProtocol.StatusCompleted || s.Aggregate is null);
            return consistent ? s : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
