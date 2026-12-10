using SkillMatch.Core.Skills;
using SkillMatch.Core.Validation;

namespace SkillMatch.Core.Dataset;

/// <summary>Structural and content validation of the synthetic dataset. Returns human-readable problems.</summary>
public static class DatasetValidator
{
    public static IReadOnlyList<string> Validate(SyntheticDataset dataset, int currentYear) => Validate(dataset, currentYear, requireCanonicalSize: true);

    /// <summary>
    /// <paramref name="requireCanonicalSize"/> = false skips only the 80-employee/15-project size rule. It exists for
    /// independent SM-06 integration fixtures (D87); the seed command and the evaluation always require the canonical size.
    /// </summary>
    internal static IReadOnlyList<string> Validate(SyntheticDataset dataset, int currentYear, bool requireCanonicalSize)
    {
        ArgumentNullException.ThrowIfNull(dataset);
        var problems = new List<string>();

        if (dataset.FileVersions.Any(v => v != SyntheticDataset.CurrentVersion))
        {
            problems.Add($"All dataset files must declare datasetVersion '{SyntheticDataset.CurrentVersion}'.");
        }

        if (requireCanonicalSize && dataset.Employees.Count != SyntheticDataset.ExpectedEmployees)
        {
            problems.Add($"Expected {SyntheticDataset.ExpectedEmployees} employees, found {dataset.Employees.Count}.");
        }

        if (requireCanonicalSize && dataset.Projects.Count != SyntheticDataset.ExpectedProjects)
        {
            problems.Add($"Expected {SyntheticDataset.ExpectedProjects} projects, found {dataset.Projects.Count}.");
        }

        var keys = new HashSet<string>(StringComparer.Ordinal);
        var ids = new HashSet<Guid>();
        void CheckIdentity(string key, Guid id)
        {
            if (string.IsNullOrWhiteSpace(key) || !keys.Add(key))
            {
                problems.Add($"Duplicate or empty key '{key}'.");
            }

            if (!ids.Add(id))
            {
                problems.Add($"Duplicate id {id} ({key}).");
            }

            if (!string.IsNullOrWhiteSpace(key) && id != DeterministicGuid.Create(SyntheticDataset.IdNamespace, key))
            {
                problems.Add($"Id of '{key}' is not the deterministic id for its key.");
            }
        }

        var names = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var s in dataset.Skills)
        {
            CheckIdentity(s.Key, s.Id);
            problems.AddRange(EntityValidators.ValidateSkill(new SkillInput(s.Name, s.Category)).ToDictionary()
                .Select(kv => $"Skill '{s.Key}' {kv.Key}: {string.Join(" ", kv.Value)}"));
            if (s.Name != SkillNameNormalizer.Clean(s.Name))
            {
                problems.Add($"Skill '{s.Key}' name must be trimmed with single spaces.");
            }

            var normalized = SkillNameNormalizer.Normalize(s.Name);
            if (!names.TryAdd(normalized, s.Key))
            {
                problems.Add($"Skill '{s.Key}' name collides with '{names[normalized]}'.");
            }
        }

        foreach (var s in dataset.Skills)
        {
            foreach (var alias in s.Aliases ?? [])
            {
                if (!EntityValidators.ValidateAlias(new SkillAliasInput(alias)).IsValid)
                {
                    problems.Add($"Skill '{s.Key}' has an invalid alias '{alias}'.");
                    continue;
                }

                var normalized = SkillNameNormalizer.Normalize(alias);
                if (!names.TryAdd(normalized, s.Key))
                {
                    problems.Add($"Alias '{alias}' of '{s.Key}' collides with a name or alias of '{names[normalized]}'.");
                }
            }
        }

        foreach (var e in dataset.Employees)
        {
            CheckIdentity(e.Key, e.Id);
            var unknown = e.Skills.Where(s => !dataset.TryGetSkill(s.Skill, out _)).Select(s => s.Skill).ToList();
            if (unknown.Count > 0)
            {
                problems.Add($"Employee '{e.Key}' references unknown skills: {string.Join(", ", unknown)}.");
                continue;
            }

            var errors = EntityValidators.ValidateEmployee(dataset.ToEmployeeInput(e), currentYear);
            if (!errors.IsValid)
            {
                problems.Add($"Employee '{e.Key}' is invalid: {errors}");
            }

            if (e.DisplayName != e.DisplayName.Trim() || e.Title != e.Title.Trim())
            {
                problems.Add($"Employee '{e.Key}' names must be trimmed.");
            }
        }

        foreach (var p in dataset.Projects)
        {
            CheckIdentity(p.Key, p.Id);
            var unknown = p.Required.Concat(p.Preferred).Where(k => !dataset.TryGetSkill(k, out _)).ToList();
            if (unknown.Count > 0)
            {
                problems.Add($"Project '{p.Key}' references unknown skills: {string.Join(", ", unknown)}.");
                continue;
            }

            var errors = EntityValidators.ValidateProject(dataset.ToProjectInput(p));
            if (!errors.IsValid)
            {
                problems.Add($"Project '{p.Key}' is invalid: {errors}");
            }
        }

        return problems;
    }
}
