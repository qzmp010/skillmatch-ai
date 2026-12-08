using System.Text.Json;
using SkillMatch.Core.Evaluation;

namespace SkillMatch.Core.Matching;

/// <summary>Outcome of loading the held-out split. When <see cref="IsValid"/> is false, matching must fail closed.</summary>
public sealed record HeldOutSplitLoad(bool IsValid, IReadOnlySet<Guid> LockedProjectIds, string? Error)
{
    public static HeldOutSplitLoad Invalid(string error) => new(false, new HashSet<Guid>(), error);
}

/// <summary>
/// Parses and validates <c>split.json</c> for the held-out evaluation guard (P1). Only the split is read:
/// never relevance labels or review files. Any malformed or implausible content is reported as invalid.
/// </summary>
public static class HeldOutSplitPolicy
{
    public static HeldOutSplitLoad Parse(string json)
    {
        SplitFile? split;
        try
        {
            split = JsonSerializer.Deserialize<SplitFile>(json, EvaluationJson.Options);
        }
        catch (JsonException ex)
        {
            return HeldOutSplitLoad.Invalid($"split file is not valid JSON ({ex.GetType().Name}).");
        }

        if (split is null)
        {
            return HeldOutSplitLoad.Invalid("split file is empty.");
        }

        if (split.Test is null || split.Test.Count == 0)
        {
            return HeldOutSplitLoad.Invalid("split file lists no held-out test projects.");
        }

        var dev = split.Dev ?? [];
        var entries = dev.Concat(split.Test).ToList();
        if (entries.Any(e => e is null || e.Id == Guid.Empty || string.IsNullOrWhiteSpace(e.Key)))
        {
            return HeldOutSplitLoad.Invalid("split file has an entry with a missing key or id.");
        }

        if (entries.Select(e => e.Id).Distinct().Count() != entries.Count)
        {
            return HeldOutSplitLoad.Invalid("split file has duplicate project ids, or a project in both dev and test.");
        }

        return new HeldOutSplitLoad(true, split.Test.Select(e => e.Id).ToHashSet(), null);
    }
}
