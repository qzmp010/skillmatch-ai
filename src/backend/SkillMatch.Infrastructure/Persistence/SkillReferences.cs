using Microsoft.EntityFrameworkCore;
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
}
