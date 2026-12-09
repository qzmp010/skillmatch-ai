using Microsoft.EntityFrameworkCore;
using SkillMatch.Core.Domain;
using SkillMatch.Core.Embeddings;
using SkillMatch.Infrastructure.Persistence;

namespace SkillMatch.Infrastructure.Embeddings;

/// <summary>
/// Reads the current canonical embedding inputs and stored embedding rows. Used by refresh (outside any long
/// transaction) and by matching (inside its REPEATABLE READ snapshot), so both compute hashes the same way.
/// Only non-archived entities have current inputs.
/// </summary>
public static class EmbeddingSources
{
    public static async Task<Dictionary<Guid, CanonicalEmbeddingInput>> EmployeeInputsAsync(
        SkillMatchDbContext db, IReadOnlyCollection<Guid>? ids, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        var q = db.Employees.AsNoTracking().Where(e => e.ArchivedAt == null);
        if (ids is not null)
        {
            q = q.Where(e => ids.Contains(e.Id));
        }

        var rows = await q.Select(e => new
        {
            e.Id, e.Title, e.Summary, e.ExperienceText,
            Skills = e.Skills.Select(s => s.Skill!.CanonicalName).ToList(),
        }).ToListAsync(cancellationToken);
        return rows.ToDictionary(r => r.Id, r => CanonicalText.ForEmployee(new EmployeeEmbeddingSource(r.Title, r.Summary, r.ExperienceText, r.Skills)));
    }

    public static async Task<Dictionary<Guid, CanonicalEmbeddingInput>> ProjectInputsAsync(
        SkillMatchDbContext db, IReadOnlyCollection<Guid>? ids, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        var q = db.Projects.AsNoTracking().Where(p => p.ArchivedAt == null);
        if (ids is not null)
        {
            q = q.Where(p => ids.Contains(p.Id));
        }

        var rows = await q.Select(p => new
        {
            p.Id, p.Description,
            Skills = p.Skills.Select(s => new { s.Kind, s.Skill!.CanonicalName }).ToList(),
        }).ToListAsync(cancellationToken);
        return rows.ToDictionary(r => r.Id, r => CanonicalText.ForProject(new ProjectEmbeddingSource(
            r.Description,
            r.Skills.Where(s => s.Kind == SkillKind.Required).Select(s => s.CanonicalName).ToList(),
            r.Skills.Where(s => s.Kind == SkillKind.Preferred).Select(s => s.CanonicalName).ToList())));
    }

    public static async Task<Dictionary<Guid, StoredEmbedding>> StoredEmployeesAsync(
        SkillMatchDbContext db, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        var rows = await db.EmployeeEmbeddings.AsNoTracking().Where(e => ids.Contains(e.EmployeeId)).ToListAsync(cancellationToken);
        return rows.ToDictionary(r => r.EmployeeId, ToStored);
    }

    public static async Task<Dictionary<Guid, StoredEmbedding>> StoredProjectsAsync(
        SkillMatchDbContext db, IReadOnlyCollection<Guid> ids, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(db);
        var rows = await db.ProjectEmbeddings.AsNoTracking().Where(e => ids.Contains(e.ProjectId)).ToListAsync(cancellationToken);
        return rows.ToDictionary(r => r.ProjectId, ToStored);
    }

    private static StoredEmbedding ToStored(EmbeddingRow r) =>
        new(r.ModelId, r.ModelDigest, r.TemplateVersion, r.PromptRole, r.Dimensions, r.InputHash, r.Embedding.ToArray());
}
