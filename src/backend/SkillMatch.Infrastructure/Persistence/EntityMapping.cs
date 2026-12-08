using SkillMatch.Core.Domain;
using SkillMatch.Core.Validation;

namespace SkillMatch.Infrastructure.Persistence;

/// <summary>Maps between normalized input records and entities. Child rows are updated in place by skill ID.</summary>
public static class EntityMapping
{
    public static EmployeeInput ToInput(Employee e)
    {
        ArgumentNullException.ThrowIfNull(e);
        return new EmployeeInput(
            e.DisplayName,
            e.Title,
            e.Department,
            e.Summary,
            e.ExperienceText,
            e.TotalYears,
            e.Availability,
            e.Skills.Select(s => new EmployeeSkillInput(s.SkillId, s.Proficiency, s.Years, s.Evidence, s.Source)).ToList(),
            e.Certifications.Select(c => new CertificationInput(c.Name, c.Issuer, c.Year)).ToList());
    }

    public static ProjectInput ToInput(Project p)
    {
        ArgumentNullException.ThrowIfNull(p);
        return new ProjectInput(
            p.Name,
            p.Description,
            p.MinimumYears,
            p.AvailabilityRequired,
            p.Status,
            p.StartDate,
            p.EndDate,
            p.Skills.Select(s => new ProjectSkillInput(s.SkillId, s.Kind, s.Notes)).ToList());
    }

    /// <summary>Applies normalized, validated input. <paramref name="certificationId"/> supplies IDs for new certification rows.</summary>
    public static void Apply(Employee e, EmployeeInput n, Func<int, Guid> certificationId)
    {
        ArgumentNullException.ThrowIfNull(e);
        ArgumentNullException.ThrowIfNull(n);
        ArgumentNullException.ThrowIfNull(certificationId);
        e.DisplayName = n.DisplayName!;
        e.Title = n.Title!;
        e.Department = n.Department;
        e.Summary = n.Summary ?? string.Empty;
        e.ExperienceText = n.ExperienceText ?? string.Empty;
        e.TotalYears = n.TotalYears;
        e.Availability = n.Availability!;

        var wanted = n.Skills!.ToDictionary(s => s.SkillId);
        e.Skills.RemoveAll(s => !wanted.ContainsKey(s.SkillId));
        foreach (var input in n.Skills!)
        {
            var row = e.Skills.FirstOrDefault(s => s.SkillId == input.SkillId);
            if (row is null)
            {
                row = new EmployeeSkill { EmployeeId = e.Id, SkillId = input.SkillId };
                e.Skills.Add(row);
            }

            row.Proficiency = input.Proficiency;
            row.Years = input.Years;
            row.Evidence = input.Evidence;
            row.Source = input.Source ?? SkillSource.Manual;
        }

        // Certifications have no natural key: keep rows whose content is unchanged, replace the rest.
        var certs = n.Certifications!;
        var keep = new List<EmployeeCertification>();
        var remaining = e.Certifications.ToList();
        for (var i = 0; i < certs.Count; i++)
        {
            var c = certs[i];
            var match = remaining.FirstOrDefault(r => r.Name == c.Name && r.Issuer == c.Issuer && r.Year == c.Year);
            if (match is not null)
            {
                remaining.Remove(match);
                keep.Add(match);
            }
            else
            {
                keep.Add(new EmployeeCertification { Id = certificationId(i), EmployeeId = e.Id, Name = c.Name!, Issuer = c.Issuer, Year = c.Year });
            }
        }

        e.Certifications.RemoveAll(r => remaining.Contains(r));
        foreach (var c in keep.Where(c => !e.Certifications.Contains(c)))
        {
            e.Certifications.Add(c);
        }
    }

    public static void Apply(Project p, ProjectInput n)
    {
        ArgumentNullException.ThrowIfNull(p);
        ArgumentNullException.ThrowIfNull(n);
        p.Name = n.Name!;
        p.Description = n.Description!;
        p.MinimumYears = n.MinimumYears;
        p.AvailabilityRequired = n.AvailabilityRequired ?? false;
        p.Status = n.Status!;
        p.StartDate = n.StartDate;
        p.EndDate = n.EndDate;

        var wanted = n.Skills!.ToDictionary(s => s.SkillId);
        p.Skills.RemoveAll(s => !wanted.ContainsKey(s.SkillId));
        foreach (var input in n.Skills!)
        {
            var row = p.Skills.FirstOrDefault(s => s.SkillId == input.SkillId);
            if (row is null)
            {
                row = new ProjectSkill { ProjectId = p.Id, SkillId = input.SkillId };
                p.Skills.Add(row);
            }

            row.Kind = input.Kind!;
            row.Notes = input.Notes;
        }
    }
}
