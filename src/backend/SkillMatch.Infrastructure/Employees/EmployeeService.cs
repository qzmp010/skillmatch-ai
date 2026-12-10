using Microsoft.EntityFrameworkCore;
using SkillMatch.Core.Dataset;
using SkillMatch.Core.Domain;
using SkillMatch.Core.Skills;
using SkillMatch.Core.Validation;
using SkillMatch.Infrastructure.Common;
using SkillMatch.Infrastructure.Persistence;

namespace SkillMatch.Infrastructure.Employees;

public sealed record EmployeeSkillDto(Guid SkillId, string SkillName, int? Proficiency, decimal? Years, string? Evidence, string Source);

public sealed record CertificationDto(string Name, string? Issuer, int? Year);

public sealed record EmployeeDto(
    Guid Id,
    string DisplayName,
    string Title,
    string? Department,
    string Summary,
    string ExperienceText,
    decimal? TotalYears,
    string Availability,
    IReadOnlyList<EmployeeSkillDto> Skills,
    IReadOnlyList<CertificationDto> Certifications,
    DateTimeOffset? ArchivedAt,
    DateTimeOffset CreatedAt,
    DateTimeOffset UpdatedAt);

public sealed record EmployeeListItemDto(
    Guid Id,
    string DisplayName,
    string Title,
    string? Department,
    decimal? TotalYears,
    string Availability,
    IReadOnlyList<string> Skills,
    DateTimeOffset? ArchivedAt);

public sealed record EmployeeQuery(string? Q, string? Availability, Guid? SkillId, bool IncludeArchived = false, int Page = 1, int PageSize = 25);

/// <summary>Employee CRUD. Archive sets <c>archived_at</c>; archived employees are hidden from lists by default.</summary>
public sealed class EmployeeService(SkillMatchDbContext db, TimeProvider time)
{
    public async Task<ServiceResult<PagedResult<EmployeeListItemDto>>> ListAsync(EmployeeQuery query, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(query);
        var errors = new ValidationErrors();
        Paging.Validate(errors, query.Page, query.PageSize, query.Q);
        errors.OneOf("availability", query.Availability, Availability.All, required: false);
        if (!errors.IsValid)
        {
            return ServiceResult.Invalid<PagedResult<EmployeeListItemDto>>(errors);
        }

        var q = db.Employees.AsNoTracking();
        if (!query.IncludeArchived)
        {
            q = q.Where(e => e.ArchivedAt == null);
        }

        if (query.Availability is not null)
        {
            q = q.Where(e => e.Availability == query.Availability);
        }

        if (query.SkillId is { } skillId)
        {
            q = q.Where(e => e.Skills.Any(s => s.SkillId == skillId));
        }

        if (!string.IsNullOrWhiteSpace(query.Q))
        {
            var pattern = Paging.ContainsPattern(query.Q.Trim());
            var nq = SkillNameNormalizer.Normalize(query.Q);
            q = q.Where(e =>
                EF.Functions.ILike(e.DisplayName, pattern, "\\")
                || EF.Functions.ILike(e.Title, pattern, "\\")
                || e.Skills.Any(s => s.Skill!.NormalizedName.Contains(nq) || s.Skill.Aliases.Any(a => a.NormalizedAlias.Contains(nq))));
        }

        var total = await q.CountAsync(cancellationToken);
        var rows = await q.OrderBy(e => e.DisplayName).ThenBy(e => e.Id)
            .Skip((query.Page - 1) * query.PageSize).Take(query.PageSize)
            .Select(e => new
            {
                e.Id, e.DisplayName, e.Title, e.Department, e.TotalYears, e.Availability, e.ArchivedAt,
                Skills = e.Skills.Select(s => s.Skill!.CanonicalName).ToList(),
            })
            .ToListAsync(cancellationToken);
        var items = rows.Select(r => new EmployeeListItemDto(
            r.Id, r.DisplayName, r.Title, r.Department, r.TotalYears, r.Availability,
            r.Skills.Order(StringComparer.OrdinalIgnoreCase).ToList(), r.ArchivedAt)).ToList();
        return ServiceResult.Ok(new PagedResult<EmployeeListItemDto>(items, total, query.Page, query.PageSize));
    }

    public async Task<ServiceResult<EmployeeDto>> GetAsync(Guid id, CancellationToken cancellationToken)
    {
        var e = await Load(id).AsNoTracking().SingleOrDefaultAsync(cancellationToken);
        return e is null ? ServiceResult.NotFound<EmployeeDto>("Employee not found.") : ServiceResult.Ok(ToDto(e));
    }

    public async Task<ServiceResult<EmployeeDto>> CreateAsync(EmployeeInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var errors = EntityValidators.ValidateEmployee(input, time.GetUtcNow().Year);
        var n = InputNormalizer.Employee(input);
        if (errors.IsValid)
        {
            await SkillReferences.CheckAsync(db, n.Skills!.Select(s => s.SkillId).ToList(), errors, cancellationToken);
            await SkillReferences.CheckAiEvidenceAsync(db, n.Skills!, errors, cancellationToken);
        }

        if (!errors.IsValid)
        {
            return ServiceResult.Invalid<EmployeeDto>(errors);
        }

        var employee = new Employee { Id = Guid.NewGuid() };
        EntityMapping.Apply(employee, n, _ => Guid.NewGuid());
        db.Employees.Add(employee);
        await db.SaveChangesAsync(cancellationToken);
        return await GetAsync(employee.Id, cancellationToken);
    }

    public async Task<ServiceResult<EmployeeDto>> UpdateAsync(Guid id, EmployeeInput input, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(input);
        var employee = await Load(id).SingleOrDefaultAsync(cancellationToken);
        if (employee is null)
        {
            return ServiceResult.NotFound<EmployeeDto>("Employee not found.");
        }

        if (employee.ArchivedAt is not null)
        {
            return ServiceResult.Conflict<EmployeeDto>("Archived employees cannot be edited.");
        }

        var errors = EntityValidators.ValidateEmployee(input, time.GetUtcNow().Year);
        var n = InputNormalizer.Employee(input);
        if (errors.IsValid)
        {
            await SkillReferences.CheckAsync(db, n.Skills!.Select(s => s.SkillId).ToList(), errors, cancellationToken);
            await SkillReferences.CheckAiEvidenceAsync(db, n.Skills!, errors, cancellationToken);
        }

        if (!errors.IsValid)
        {
            return ServiceResult.Invalid<EmployeeDto>(errors);
        }

        EntityMapping.Apply(employee, n, _ => Guid.NewGuid());
        db.Touch(employee);
        await db.SaveChangesAsync(cancellationToken);
        return await GetAsync(id, cancellationToken);
    }

    /// <summary>Archives (soft-deletes). Idempotent: archiving an archived employee keeps the original timestamp.</summary>
    public async Task<ServiceResult<bool>> ArchiveAsync(Guid id, CancellationToken cancellationToken)
    {
        var employee = await db.Employees.SingleOrDefaultAsync(e => e.Id == id, cancellationToken);
        if (employee is null)
        {
            return ServiceResult.NotFound<bool>("Employee not found.");
        }

        if (employee.ArchivedAt is null)
        {
            employee.ArchivedAt = time.GetUtcNow();
            await db.SaveChangesAsync(cancellationToken);
        }

        return ServiceResult.Ok(true);
    }

    private IQueryable<Employee> Load(Guid id) =>
        db.Employees.Where(e => e.Id == id)
            .Include(e => e.Skills).ThenInclude(s => s.Skill)
            .Include(e => e.Certifications)
            .AsSplitQuery();

    private static EmployeeDto ToDto(Employee e) => new(
        e.Id, e.DisplayName, e.Title, e.Department, e.Summary, e.ExperienceText, e.TotalYears, e.Availability,
        e.Skills.OrderBy(s => s.Skill!.CanonicalName, StringComparer.OrdinalIgnoreCase)
            .Select(s => new EmployeeSkillDto(s.SkillId, s.Skill!.CanonicalName, s.Proficiency, s.Years, s.Evidence, s.Source)).ToList(),
        e.Certifications.OrderBy(c => c.Name, StringComparer.OrdinalIgnoreCase).ThenBy(c => c.Year)
            .Select(c => new CertificationDto(c.Name, c.Issuer, c.Year)).ToList(),
        e.ArchivedAt, e.CreatedAt, e.UpdatedAt);
}
