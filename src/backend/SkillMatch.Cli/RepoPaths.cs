namespace SkillMatch.Cli;

/// <summary>Locations of the versioned data files, resolved from the repository root (the folder with SkillMatch.slnx).</summary>
public sealed record RepoPaths(string Root)
{
    public string SyntheticDir => Path.Combine(Root, "data", "synthetic", "v1");
    public string EvaluationDir => Path.Combine(Root, "data", "evaluation", "v1");
    public string SplitFile => Path.Combine(EvaluationDir, "split.json");
    public string LabelsFile => Path.Combine(EvaluationDir, "labels.json");
    public string SampleFile => Path.Combine(EvaluationDir, "ineligible-sample.json");
    public string ReviewDir => Path.Combine(EvaluationDir, "review");
    public string ReviewCsv => Path.Combine(ReviewDir, "labels-review.csv");
    public string ComparisonCsv => Path.Combine(ReviewDir, "labels-comparison.csv");

    public static RepoPaths Find(string? explicitRoot)
    {
        if (explicitRoot is not null)
        {
            return new RepoPaths(Path.GetFullPath(explicitRoot));
        }

        for (var dir = new DirectoryInfo(Directory.GetCurrentDirectory()); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "SkillMatch.slnx")))
            {
                return new RepoPaths(dir.FullName);
            }
        }

        throw new CliUsageException("Repository root not found (no SkillMatch.slnx above the current directory). Run from the repo or pass --repo <path>.");
    }
}

public sealed class CliUsageException(string message) : Exception(message);

public static class AtomicFile
{
    /// <summary>Writes to a temporary file in the same directory, then renames over the target (atomic on one volume).</summary>
    public static void WriteAllText(string path, string content, bool utf8Bom = false)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
        Directory.CreateDirectory(dir);
        var temp = Path.Combine(dir, $".{Path.GetFileName(path)}.{Guid.NewGuid():N}.tmp");
        try
        {
            File.WriteAllText(temp, content, new System.Text.UTF8Encoding(utf8Bom));
            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }
    }
}
