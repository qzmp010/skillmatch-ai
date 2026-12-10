namespace SkillMatch.Cli;

/// <summary>Tiny argument parser: positionals plus <c>--name value</c> and <c>--flag</c> options.</summary>
public sealed class CliOptions
{
    private static readonly HashSet<string> Flags = new(StringComparer.Ordinal) { "dry-run", "stale", "status", "confirm-held-out-evaluation" };
    private readonly Dictionary<string, string?> _options = new(StringComparer.Ordinal);
    private readonly HashSet<string> _consumed = new(StringComparer.Ordinal) { "repo" };

    public List<string> Positionals { get; } = [];

    public string? Repo => _options.GetValueOrDefault("repo");

    public static CliOptions Parse(string[] args)
    {
        var o = new CliOptions();
        for (var i = 0; i < args.Length; i++)
        {
            var a = args[i];
            if (a.StartsWith("--", StringComparison.Ordinal))
            {
                var name = a[2..];
                if (Flags.Contains(name))
                {
                    o._options[name] = null;
                }
                else if (i + 1 < args.Length && !args[i + 1].StartsWith("--", StringComparison.Ordinal))
                {
                    o._options[name] = args[++i];
                }
                else
                {
                    throw new CliUsageException($"Option --{name} needs a value.");
                }
            }
            else
            {
                o.Positionals.Add(a);
            }
        }

        return o;
    }

    public bool Flag(string name)
    {
        _consumed.Add(name);
        return _options.ContainsKey(name);
    }

    public string? Value(string name)
    {
        _consumed.Add(name);
        return _options.GetValueOrDefault(name);
    }

    public void EnsureNoUnknown()
    {
        var unknown = _options.Keys.Where(k => !_consumed.Contains(k)).ToList();
        if (unknown.Count > 0)
        {
            throw new CliUsageException($"Unknown option(s): {string.Join(", ", unknown.Select(u => "--" + u))}.");
        }
    }
}
