using Microsoft.EntityFrameworkCore;
using SkillMatch.Core.Dataset;
using SkillMatch.Core.Domain;
using SkillMatch.Core.Validation;
using SkillMatch.Infrastructure.Common;
using SkillMatch.Infrastructure.Persistence;

namespace SkillMatch.Infrastructure.Projects;

public sealed record ProjectSkillDto(Guid SkillId, string SkillName, string Kind, string? Notes);

public sealed record ProjectDto(
    Guid Id,
    string Name,
    string Description,
    decimal? MinimumYears,
    bool AvailabilityRequired,
    string Status,
    DateOnly? StartDate,
    DateOnly? EndDate,
    IReadOnlyList<ProjectSkillDto> Skills,
    DateTimeOffset? ArchivedAt,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record ProjectListItemDto(
    Guid Id,
    string Name,
    string Status,
    decimal? MinimumYears,
    bool AvailabilityRequired,
    IReadOnlyList<string> RequiredSkills,
    IReadOnlyList<string> PreferredSkills,
    DateOnly? StartDate,
    DateOnly? EndDate,
    DateTimeOffset? ArchivedAt);

public sealed record ProjectQuery(string? Q, string? Status, bool IncludeArchived = false, int Page = 1, int PageSize = 25);

/// <summary>Project CRUD with required/preferred skills (one row per skill).</summary>
public sealed class ProjectService(SkillMatchDbContext db, TimeProvider time)
{
    public async Task<ServiceResult<PagedResult<ProjectListItemDto>>> ListAsync(ProjectQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var errors = new ValidationErrors();
        Paging.Validate(errors, query.Page, query.PageSize, query.Q);
        errors.OneOf("status", query.Status, ProjectStatus.All, required: false);
        if (!errors.IsValid)
        {
            return ServiceResult.Invalid<PagedResult<ProjectListItemDto>>(errors);
        }

        var q = db.Projects.AsNoTracking();
        if (!query.IncludeArchived)
        {
            q = q.Where(p => p.ArchivedAt == null);
        }

        if (query.Status is not null)
        {
            q = q.Where(p => p.Status == query.Status);
        }

        if (!string.IsNullOrWhiteSpace(query.Q))
        {
            var pattern = Paging.ContainsPattern(query.Q.Trim());
            q = q.Where(p => EF.Functions.ILike(p.Name, pattern, "\\") || EF.Functions.ILike(p.Description, pattern, "\\"));
        }

        var total = await q.CountAsync(cancellationToken);
        var rows = await q.OrderBy(p => p.Name).ThenBy(p => p.Id)
            .Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
            .Select(p => new
            {
                p.Id, p.Name, p.Status, p.MinimumYears, p.AvailabilityRequired, p.StartDate, p.EndDate, p.ArchivedAt,
                Skills = p.Skills.Select(s => new { s.Kind, s.Skill!.CanonicalName }).ToList(),
            })
            .ToListAsync(cancellationToken);
        var items = rows.Select(r => new ProjectListItemDto(
            r.Id, r.Name, r.Status, r.MinimumYears, r.AvailabilityRequired,
            r.Skills.Where(s => s.Kind == SkillKind.Required).Select(s => s.CanonicalName).Order(StringComparer.OrdinalIgnoreCase).ToList(),
            r.Skills.Where(s => s.Kind == SkillKind.Preferred).Select(s => s.CanonicalName).Order(StringComparer.OrdinalIgnoreCase).ToList(),
            r.StartDate, r.EndDate, r.ArchivedAt)).ToList();
        return ServiceResult.Ok(new PagedResult<ProjectListItemDto>(items, total, query.Page, query.PageSize));
    }

    public async Task<ServiceResult<ProjectDto>> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var p = await Load(id).AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        return p is null ? ServiceResult.NotFound<ProjectDto>("Project not found.") : ServiceResult.Ok(ToDto(p));
    }

    public async Task<ServiceResult<ProjectDto>> CreateAsync(ProjectInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var (n, errors) = await ValidateAsync(input, cancellationToken);
        if (!errors.IsValid)
        {
            return ServiceResult.Invalid<ProjectDto>(errors);
        }

        var project = new Project { Id = Guid.NewGuid() };
        EntityMapping.Apply(project, n);
        db.Projects.Add(project);
        await db.SaveChangesAsync(cancellationToken);
        return await GetAsync(project.Id, cancellationToken);
    }

    public async Task<ServiceResult<ProjectDto>> UpdateAsync(Guid id, ProjectInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var project = await Load(id).SingleOrDefaultAsync(cancellationToken);
        if (project is null)
        {
            return ServiceResult.NotFound<ProjectDto>("Project not found.");
        }

        if (project.ArchivedAt is not null)
        {
            return ServiceResult.Conflict<ProjectDto>("Archived projects cannot be edited.");
        }

        var (n, errors) = await ValidateAsync(input, cancellationToken);
        if (!errors.IsValid)
        {
            return ServiceResult.Invalid<ProjectDto>(errors);
        }

        EntityMapping.Apply(project, n);
        db.Touch(project);
        await db.SaveChangesAsync(cancellationToken);
        return await GetAsync(id, cancellationToken);
    }

    public async Task<ServiceResult<bool>> ArchiveAsync(Guid id, CancellationToken cancellationToken)
    {
        var project = await db.Projects.SingleOrDefaultAsync(p => p.Id == id, cancellationToken);
        if (project is null)
        {
            return ServiceResult.NotFound<bool>("Project not found.");
        }

        if (project.ArchivedAt is null)
        {
            project.ArchivedAt = time.GetUtcNow();
            await db.SaveChangesAsync(cancellationToken);
        }

        return ServiceResult.Ok(true);
    }

    private async Task<(ProjectInput Normalized, ValidationErrors Errors)> ValidateAsync(ProjectInput input, CancellationToken cancellationToken)
    {
        var errors = EntityValidators.ValidateProject(input);
        var n = InputNormalizer.Project(input);
        if (errors.IsValid)
        {
            await SkillReferences.CheckAsync(db, n.Skills!.Select(s => s.SkillId).ToList(), errors, cancellationToken);
        }

        return (n, errors);
    }

    private IQueryable<Project> Load(Guid id) =>
        db.Projects.Where(p => p.Id == id).Include(p => p.Skills).ThenInclude(s => s.Skill);

    private static ProjectDto ToDto(Project p) => new(
        p.Id, p.Name, p.Description, p.MinimumYears, p.AvailabilityRequired, p.Status, p.StartDate, p.EndDate,
        p.Skills.OrderBy(s => s.Kind == SkillKind.Required ? 0 : 1).ThenBy(s => s.Skill!.CanonicalName, StringComparer.OrdinalIgnoreCase)
            .Select(s => new ProjectSkillDto(s.SkillId, s.Skill!.CanonicalName, s.Kind, s.Notes)).ToList(),
        p.ArchivedAt, p.CreatedAt, p.UpdatedAt);
}
