using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using SkillMatch.Core.Domain;
using SkillMatch.Core.Validation;

namespace SkillMatch.Core.Dataset;

/// <summary>
/// The curated, versioned synthetic dataset (EVALUATION_PLAN "Research and data"). The SHA-256 covers the
/// exact bytes of the three canonical files, so any edit produces a different dataset hash.
/// </summary>
public sealed class SyntheticDataset
{
    public const string CurrentVersion = "synthetic-v1";
    public const string IdNamespace = "skillmatch-synthetic-v1";
    public const int ExpectedEmployees = 80;
    public const int ExpectedProjects = 15;
    public static readonly IReadOnlyList<string> FileNames = ["skills.json", "employees.json", "projects.json"];

    private readonly Dictionary<string, DatasetSkill> _skillsByKey;

    private SyntheticDataset(string version, string sha256, SkillsFile skills, EmployeesFile employees, ProjectsFile projects)
    {
        Version = version;
        Sha256 = sha256;
        Skills = skills.Skills;
        Employees = employees.Employees;
        Projects = projects.Projects;
        FileVersions = [skills.DatasetVersion, employees.DatasetVersion, projects.DatasetVersion];
        _skillsByKey = new Dictionary<string, DatasetSkill>(StringComparer.Ordinal);
        foreach (var s in Skills)
        {
            _skillsByKey.TryAdd(s.Key, s);
        }
    }

    public string Version { get; }
    public string Sha256 { get; }
    public IReadOnlyList<string> FileVersions { get; }
    public IReadOnlyList<DatasetSkill> Skills { get; }
    public IReadOnlyList<DatasetEmployee> Employees { get; }
    public IReadOnlyList<DatasetProject> Projects { get; }

    public static JsonSerializerOptions JsonOptions { get; } = new(JsonSerializerDefaults.Web)
    {
        AllowTrailingCommas = false,
        ReadCommentHandling = JsonCommentHandling.Disallow,
        UnmappedMemberHandling = System.Text.Json.Serialization.JsonUnmappedMemberHandling.Disallow,
    };

    public static SyntheticDataset Load(string directory)
    {
        ArgumentException.ThrowIfNullOrEmpty(directory);
        var contents = FileNames.Select(name => File.ReadAllBytes(Path.Combine(directory, name))).ToArray();
        return Parse(contents[0], contents[1], contents[2]);
    }

    public static SyntheticDataset Parse(byte[] skillsJson, byte[] employeesJson, byte[] projectsJson)
    {
        ArgumentNullException.ThrowIfNull(skillsJson);
        ArgumentNullException.ThrowIfNull(employeesJson);
        ArgumentNullException.ThrowIfNull(projectsJson);
        var skills = Deserialize<SkillsFile>(skillsJson, "skills.json");
        var employees = Deserialize<EmployeesFile>(employeesJson, "employees.json");
        var projects = Deserialize<ProjectsFile>(projectsJson, "projects.json");
        var sha = ComputeSha256([skillsJson, employeesJson, projectsJson]);
        return new SyntheticDataset(skills.DatasetVersion, sha, skills, employees, projects);
    }

    public static string ComputeSha256(IReadOnlyList<byte[]> files)
    {
        ArgumentNullException.ThrowIfNull(files);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        for (var i = 0; i < files.Count; i++)
        {
            hash.AppendData(Encoding.UTF8.GetBytes(FileNames[i] + "\n"));
            hash.AppendData(files[i]);
            hash.AppendData("\n"u8);
        }

        return Convert.ToHexStringLower(hash.GetHashAndReset());
    }

    public bool TryGetSkill(string key, out DatasetSkill skill) => _skillsByKey.TryGetValue(key, out skill!);

    public Guid SkillId(string key) =>
        _skillsByKey.TryGetValue(key, out var s) ? s.Id : throw new KeyNotFoundException($"Unknown skill key '{key}'.");

    public DatasetSkill SkillById(Guid id) => Skills.First(s => s.Id == id);

    public EmployeeInput ToEmployeeInput(DatasetEmployee e)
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
            e.Skills.Select(s => new EmployeeSkillInput(SkillId(s.Skill), s.Proficiency, s.Years, s.Evidence, SkillSource.Manual)).ToList(),
            e.Certifications ?? []);
    }

    public ProjectInput ToProjectInput(DatasetProject p)
    {
        ArgumentNullException.ThrowIfNull(p);
        var skills = p.Required.Select(k => new ProjectSkillInput(SkillId(k), SkillKind.Required))
            .Concat(p.Preferred.Select(k => new ProjectSkillInput(SkillId(k), SkillKind.Preferred)))
            .ToList();
        return new ProjectInput(p.Name, p.Description, p.MinimumYears, p.AvailabilityRequired, p.Status, p.StartDate, p.EndDate, skills);
    }

    private static T Deserialize<T>(byte[] json, string name) =>
        JsonSerializer.Deserialize<T>(json, JsonOptions) ?? throw new InvalidDataException($"{name} is empty.");
}
