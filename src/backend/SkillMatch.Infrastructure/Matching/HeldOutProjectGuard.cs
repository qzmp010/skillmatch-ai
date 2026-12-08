using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SkillMatch.Core.Matching;

namespace SkillMatch.Infrastructure.Matching;

/// <summary>Configuration section <c>Matching</c>.</summary>
public sealed class MatchingOptions
{
    public const string SectionName = "Matching";
    public const string DefaultSplitFile = "data/evaluation/v1/split.json";

    /// <summary>
    /// The split file. A relative path resolves against the repository root (the folder containing
    /// <c>SkillMatch.slnx</c>), found by walking up from the content root and the application base directory,
    /// so the result does not depend on the working directory.
    /// </summary>
    public string SplitFile { get; set; } = DefaultSplitFile;
}

public enum HeldOutDecision
{
    Allowed,
    Locked,
    GuardUnavailable,
}

/// <summary>
/// Held-out evaluation guard (P1, amended). Always enabled, with no switch to disable it: removing it requires an
/// owner-approved code change. It fails closed: if the split file is missing, unreadable, malformed or implausible,
/// <see cref="Check"/> returns <see cref="HeldOutDecision.GuardUnavailable"/> for every project, so no ranking runs.
/// It reads only <c>split.json</c>, never labels or review files. The split is loaded once (restart to reload).
/// Every matching strategy must call <see cref="Check"/> before loading any data (SM-04 reuses it unchanged).
/// The SM-06 evaluation runner does not go through this guard; it must enforce the freeze manifest itself.
/// </summary>
public sealed partial class HeldOutProjectGuard
{
    private readonly HeldOutSplitLoad _load;

    public HeldOutProjectGuard(IOptions<MatchingOptions> options, IHostEnvironment environment, ILogger<HeldOutProjectGuard> logger)
    {
        ArgumentNullException.ThrowIfNull(options);
        ArgumentNullException.ThrowIfNull(environment);
        ArgumentNullException.ThrowIfNull(logger);
        ConfiguredPath = options.Value.SplitFile;
        _load = Load(ConfiguredPath, [environment.ContentRootPath, AppContext.BaseDirectory]);
        if (_load.IsValid)
        {
            LogLoaded(logger, _load.LockedProjectIds.Count);
        }
        else
        {
            LogInvalid(logger, _load.Error ?? "unknown");
        }
    }

    public string ConfiguredPath { get; }

    public bool IsValid => _load.IsValid;

    public string? Error => _load.Error;

    /// <summary>Locked held-out project IDs in canonical UUID order (empty when the guard is invalid).</summary>
    public IReadOnlyList<Guid> LockedProjectIds => _load.LockedProjectIds.Order(CanonicalUuidOrder.Instance).ToList();

    public HeldOutDecision Check(Guid projectId) =>
        !_load.IsValid ? HeldOutDecision.GuardUnavailable
        : _load.LockedProjectIds.Contains(projectId) ? HeldOutDecision.Locked
        : HeldOutDecision.Allowed;

    /// <summary>Resolves and loads the split file. Exposed for tests.</summary>
    public static HeldOutSplitLoad Load(string? configuredPath, IEnumerable<string?> searchStarts)
    {
        ArgumentNullException.ThrowIfNull(searchStarts);
        if (string.IsNullOrWhiteSpace(configuredPath))
        {
            return HeldOutSplitLoad.Invalid("Matching:SplitFile is not configured.");
        }

        string path;
        if (Path.IsPathRooted(configuredPath))
        {
            path = configuredPath;
        }
        else
        {
            var root = searchStarts.Select(FindRepositoryRoot).FirstOrDefault(r => r is not null);
            if (root is null)
            {
                return HeldOutSplitLoad.Invalid("repository root (SkillMatch.slnx) not found; cannot resolve the split file.");
            }

            path = Path.GetFullPath(Path.Combine(root, configuredPath));
        }

        if (!File.Exists(path))
        {
            return HeldOutSplitLoad.Invalid($"split file not found ({configuredPath}).");
        }

        string json;
        try
        {
            json = File.ReadAllText(path);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return HeldOutSplitLoad.Invalid($"split file could not be read ({ex.GetType().Name}).");
        }

        return HeldOutSplitPolicy.Parse(json);
    }

    private static string? FindRepositoryRoot(string? start)
    {
        if (string.IsNullOrWhiteSpace(start))
        {
            return null;
        }

        for (var dir = new DirectoryInfo(start); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "SkillMatch.slnx")))
            {
                return dir.FullName;
            }
        }

        return null;
    }

    [LoggerMessage(Level = LogLevel.Information, Message = "Held-out evaluation guard loaded: {Count} test projects locked for interactive matching.")]
    private static partial void LogLoaded(ILogger logger, int count);

    [LoggerMessage(Level = LogLevel.Error, Message = "Held-out evaluation guard is INVALID; all matching requests are refused (fail closed): {Error}")]
    private static partial void LogInvalid(ILogger logger, string error);
}
