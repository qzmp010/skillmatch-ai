using Microsoft.EntityFrameworkCore;
using SkillMatch.Core.Domain;
using SkillMatch.Core.Extraction;
using SkillMatch.Core.Validation;

namespace SkillMatch.Infrastructure.Persistence;

internal static class SkillReferences
{
    /// <summary>Adds a field error for every skill ID that does not exist in the catalog (invalid FK → 400).</summary>
    public static async Task CheckAsync(SkillMatchDbContext db, IReadOnlyList<Guid> skillIds, ValidationErrors errors, CancellationToken cancellationToken)
    {
        if (skillIds.Count == 0)
        {
            return;
        }

        var distinct = skillIds.Distinct().ToList();
        var known = await db.Skills.AsNoTracking().Where(s => distinct.Contains(s.Id)).Select(s => s.Id).ToListAsync(cancellationToken);
        var knownSet = known.ToHashSet();
        for (var i = 0; i < skillIds.Count; i++)
        {
            if (!knownSet.Contains(skillIds[i]))
            {
                errors.Add($"skills[{i}].skillId", "Unknown skill. Select an existing skill or add it to the catalog first.");
            }
        }
    }

    /// <summary>
    /// SM-05 (D83): every <c>ai_confirmed</c> employee skill's evidence must name the selected canonical skill or one of
    /// its aliases (the extraction mention rule). Rows with missing evidence or unknown skills are reported elsewhere.
    /// </summary>
    public static async Task CheckAiEvidenceAsync(SkillMatchDbContext db, IReadOnlyList<EmployeeSkillInput> skills, ValidationErrors errors, CancellationToken cancellationToken)
    {
        var ids = skills.Where(s => s.Source == SkillSource.AiConfirmed && !string.IsNullOrWhiteSpace(s.Evidence)).Select(s => s.SkillId).Distinct().ToList();
        if (ids.Count == 0)
        {
            return;
        }

        var names = await db.Skills.AsNoTracking().Where(s => ids.Contains(s.Id))
            .Select(s => new { s.Id, s.CanonicalName, Aliases = s.Aliases.Select(a => a.Alias).ToList() })
            .ToDictionaryAsync(s => s.Id, s => s.Aliases.Prepend(s.CanonicalName).ToList(), cancellationToken);
        for (var i = 0; i < skills.Count; i++)
        {
            var s = skills[i];
            if (s.Source == SkillSource.AiConfirmed && !string.IsNullOrWhiteSpace(s.Evidence)
                && names.TryGetValue(s.SkillId, out var skillNames) && !EvidenceText.MentionsAny(s.Evidence, skillNames))
            {
                errors.Add($"skills[{i}].evidence", "The evidence of an AI-confirmed skill must name that skill or one of its aliases. Choose the matching skill or make it manual.");
            }
        }
    }
}
