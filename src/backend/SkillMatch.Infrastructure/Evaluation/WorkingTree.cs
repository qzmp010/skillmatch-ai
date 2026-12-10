using System.Diagnostics;

namespace SkillMatch.Infrastructure.Evaluation;

/// <summary>Read-only Git queries used by freeze creation and verification. Never writes to the repository.</summary>
public interface IWorkingTreeInspector
{
    string Head();

    string Tree(string commit);

    bool IsAncestor(string ancestor, string descendant);

    /// <summary>Paths that differ between two commits.</summary>
    IReadOnlyList<string> ChangedFiles(string fromCommit, string toCommit);

    /// <summary>Tracked modifications and untracked, non-ignored files (git status --porcelain --untracked-files=all).</summary>
    IReadOnlyList<string> DirtyEntries();

    /// <summary>Tracked files at HEAD.</summary>
    IReadOnlyList<string> TrackedFiles();
}

/// <summary>Runs the local <c>git</c> executable with an argument list (no shell). Fails closed on any error.</summary>
public sealed class GitWorkingTreeInspector(string repositoryRoot) : IWorkingTreeInspector
{
    public string Head() => Run("rev-parse", "HEAD").Trim();

    public string Tree(string commit) => Run("rev-parse", commit + "^{tree}").Trim();

    public bool IsAncestor(string ancestor, string descendant) => RunExit("merge-base", "--is-ancestor", ancestor, descendant) == 0;

    public IReadOnlyList<string> ChangedFiles(string fromCommit, string toCommit) => Lines(Run("diff", "--name-only", "--no-renames", fromCommit, toCommit));

    public IReadOnlyList<string> DirtyEntries() => Lines(Run("status", "--porcelain=v1", "--untracked-files=all"));

    public IReadOnlyList<string> TrackedFiles() => Lines(Run("ls-files", "-z").Replace('\0', '\n'));

    private static List<string> Lines(string output) =>
        output.Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(l => l.TrimEnd('\r')).Where(l => l.Length > 0).ToList();

    private string Run(params string[] args)
    {
        var (code, output, _) = Execute(args);
        if (code != 0)
        {
            throw new EvaluationSafetyException($"git {args[0]} failed (exit {code}). Freeze verification fails closed.");
        }

        return output;
    }

    private int RunExit(params string[] args) => Execute(args).Code;

    private (int Code, string Output, string Error) Execute(string[] args)
    {
        var start = new ProcessStartInfo("git")
        {
            WorkingDirectory = repositoryRoot,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
        };
        start.ArgumentList.Add("-c");
        start.ArgumentList.Add("core.quotepath=off");
        foreach (var a in args)
        {
            start.ArgumentList.Add(a);
        }

        using var process = Process.Start(start) ?? throw new EvaluationSafetyException("git could not be started.");
        var output = process.StandardOutput.ReadToEndAsync();
        var error = process.StandardError.ReadToEndAsync();
        process.WaitForExit();
        return (process.ExitCode, output.GetAwaiter().GetResult(), error.GetAwaiter().GetResult());
    }
}
