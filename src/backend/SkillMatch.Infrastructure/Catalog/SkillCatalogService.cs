using Microsoft.EntityFrameworkCore;
using SkillMatch.Core.Domain;
using SkillMatch.Core.Extraction;
using SkillMatch.Core.Skills;
using SkillMatch.Core.Validation;
using SkillMatch.Infrastructure.Common;
using SkillMatch.Infrastructure.Persistence;

namespace SkillMatch.Infrastructure.Catalog;

public sealed record SkillDto(Guid Id, string CanonicalName, string? Category, IReadOnlyList<string> Aliases);

/// <summary>Canonical skill catalog: search by name or alias, add skills and aliases without collisions.</summary>
public sealed class SkillCatalogService(SkillMatchDbContext db)
{
    public const int SearchLimit = 50;

    public async Task<ServiceResult<IReadOnlyList<SkillDto>>> SearchAsync(string? q, CancellationToken cancellationToken)
    {
        var errors = new ValidationErrors();
        errors.MaxLength("q", q, Paging.MaxQueryLength);
        if (!errors.IsValid)
        {
            return ServiceResult.Invalid<IReadOnlyList<SkillDto>>(errors);
        }

        var query = db.Skills.AsNoTracking().Include(s => s.Aliases).AsQueryable();
        var nq = string.IsNullOrWhiteSpace(q) ? null : SkillNameNormalizer.Normalize(q);
        if (nq is not null)
        {
            query = query.Where(s => s.NormalizedName.Contains(nq) || s.Aliases.Any(a => a.NormalizedAlias.Contains(nq)));
        }

        var skills = await query.ToListAsync(cancellationToken);
        var ordered = skills
            .OrderBy(s => nq is null ? 0 : Rank(s, nq))
            .ThenBy(s => s.NormalizedName, StringComparer.Ordinal)
            .Take(SearchLimit)
            .Select(ToDto)
            .ToList();
        return ServiceResult.Ok<IReadOnlyList<SkillDto>>(ordered);
    }

    public async Task<ServiceResult<SkillDto>> CreateAsync(SkillInput input, CancellationToken cancellationToken)
    {
        var errors = EntityValidators.ValidateSkill(input);
        if (!errors.IsValid)
        {
            return ServiceResult.Invalid<SkillDto>(errors);
        }

        var name = SkillNameNormalizer.Clean(input.Name)!;
        var normalized = SkillNameNormalizer.Normalize(name);
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
        await CatalogLock.AcquireAsync(db, cancellationToken);
        var existing = await FindByNameOrAliasAsync(normalized, cancellationToken);
        if (existing is not null)
        {
            return ServiceResult.Conflict<SkillDto>($"'{name}' already exists as skill '{existing.Value.Name}'.", existing.Value.Id);
        }

        var skill = new Skill
        {
            Id = Guid.NewGuid(),
            CanonicalName = name,
            NormalizedName = normalized,
            Category = string.IsNullOrWhiteSpace(input.Category) ? null : input.Category.Trim(),
        };
        db.Skills.Add(skill);
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            await tx.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (DbErrors.IsUniqueViolation(ex))
        {
            return ServiceResult.Conflict<SkillDto>($"'{name}' already exists.");
        }

        return ServiceResult.Ok<SkillDto>(ToDto(skill));
    }

    public async Task<ServiceResult<SkillDto>> AddAliasAsync(Guid skillId, SkillAliasInput input, CancellationToken cancellationToken)
    {
        var errors = EntityValidators.ValidateAlias(input);
        if (!errors.IsValid)
        {
            return ServiceResult.Invalid<SkillDto>(errors);
        }

        var alias = SkillNameNormalizer.Clean(input.Alias)!;
        var normalized = SkillNameNormalizer.Normalize(alias);
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
        await CatalogLock.AcquireAsync(db, cancellationToken);
        var skill = await db.Skills.Include(s => s.Aliases).SingleOrDefaultAsync(s => s.Id == skillId, cancellationToken);
        if (skill is null)
        {
            return ServiceResult.NotFound<SkillDto>("Skill not found.");
        }

        var existing = await FindByNameOrAliasAsync(normalized, cancellationToken);
        if (existing is not null)
        {
            return ServiceResult.Conflict<SkillDto>($"'{alias}' is already used by skill '{existing.Value.Name}'.", existing.Value.Id);
        }

        skill.Aliases.Add(new SkillAlias { Id = Guid.NewGuid(), SkillId = skill.Id, Alias = alias, NormalizedAlias = normalized });
        try
        {
            await db.SaveChangesAsync(cancellationToken);
            await tx.CommitAsync(cancellationToken);
        }
        catch (DbUpdateException ex) when (DbErrors.IsUniqueViolation(ex))
        {
            return ServiceResult.Conflict<SkillDto>($"'{alias}' is already in use.");
        }

        return ServiceResult.Ok<SkillDto>(ToDto(skill));
    }

    /// <summary>Finds a skill whose canonical name or any alias normalizes to <paramref name="normalized"/>.</summary>
    internal async Task<(Guid Id, string Name)?> FindByNameOrAliasAsync(string normalized, CancellationToken cancellationToken)
    {
        var byName = await db.Skills.AsNoTracking().Where(s => s.NormalizedName == normalized)
            .Select(s => new { s.Id, s.CanonicalName }).FirstOrDefaultAsync(cancellationToken);
        if (byName is not null)
        {
            return (byName.Id, byName.CanonicalName);
        }

        var byAlias = await db.SkillAliases.AsNoTracking().Where(a => a.NormalizedAlias == normalized)
            .Join(db.Skills, a => a.SkillId, s => s.Id, (a, s) => new { s.Id, s.CanonicalName })
            .FirstOrDefaultAsync(cancellationToken);
        return byAlias is null ? null : (byAlias.Id, byAlias.CanonicalName);
    }

    /// <summary>
    /// Exact name-or-alias resolution for extraction suggestions (<see cref="SkillNameNormalizer.Normalize"/> equality only;
    /// no fuzzy or substring matching). Returns the canonical skill with its aliases, or null. Read-only.
    /// </summary>
    public async Task<CatalogSkill?> ResolveExactAsync(string name, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(name);
        var found = await FindByNameOrAliasAsync(SkillNameNormalizer.Normalize(name), cancellationToken);
        if (found is null)
        {
            return null;
        }

        var aliases = await db.SkillAliases.AsNoTracking().Where(a => a.SkillId == found.Value.Id).Select(a => a.Alias).ToListAsync(cancellationToken);
        return new CatalogSkill(found.Value.Id, found.Value.Name, aliases.Order(StringComparer.OrdinalIgnoreCase).ToList());
    }

    private static int Rank(Skill s, string nq)
    {
        if (s.NormalizedName == nq || s.Aliases.Any(a => a.NormalizedAlias == nq))
        {
            return 0;
        }

        return s.NormalizedName.StartsWith(nq, StringComparison.Ordinal) || s.Aliases.Any(a => a.NormalizedAlias.StartsWith(nq, StringComparison.Ordinal)) ? 1 : 2;
    }

    internal static SkillDto ToDto(Skill s) =>
        new(s.Id, s.CanonicalName, s.Category, s.Aliases.Select(a => a.Alias).Order(StringComparer.OrdinalIgnoreCase).ToList());
}
