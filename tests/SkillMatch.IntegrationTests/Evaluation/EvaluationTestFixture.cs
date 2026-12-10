using System.Text.Json;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using SkillMatch.Core.Dataset;
using SkillMatch.Core.Domain;
using SkillMatch.Core.Embeddings;
using SkillMatch.Core.Evaluation;
using SkillMatch.Core.Matching;
using SkillMatch.Infrastructure.Embeddings;
using SkillMatch.Infrastructure.Evaluation;
using SkillMatch.Infrastructure.Persistence;
using SkillMatch.Infrastructure.Seeding;
using SkillMatch.IntegrationTests.Infrastructure;

namespace SkillMatch.IntegrationTests.Evaluation;

/// <summary>
/// TEST-ONLY independent evaluation fixture: a tiny synthetic dataset (8 employees, 2 dev and 2 test projects) with its own
/// deterministic keys, split, ineligible sample and fixture grades, written to a temporary "repository" folder. It shares
/// nothing with the canonical synthetic-v1 data or its labels. Rankings run only against the guarded skillmatch_test
/// database with a fake embedding provider.
/// </summary>
public sealed class EvaluationTestFixture : IAsyncDisposable
{
    public const string ImplementationCommit = "cccccccccccccccccccccccccccccccccccccccc";
    public const string FreezeCommit = "ffffffffffffffffffffffffffffffffffffffff";

    public static readonly EvaluationDatabaseTarget TestTarget = new(TestDatabaseGuard.RequiredDatabase, TestDatabaseGuard.RequiredPort);

    /// <summary>Fixture grades (project key → employee key → grade); independent of any real judgment.</summary>
    public static readonly Dictionary<string, Dictionary<string, int>> Grades = new()
    {
        ["fx-test-1"] = new() { ["fx-emp-1"] = 3, ["fx-emp-7"] = 2, ["fx-emp-4"] = 1, ["fx-emp-2"] = 2, ["fx-emp-6"] = 0, ["fx-emp-3"] = 3 },
        ["fx-test-2"] = new() { ["fx-emp-5"] = 2, ["fx-emp-6"] = 0, ["fx-emp-7"] = 3 },
    };

    private EvaluationTestFixture(string root, SyntheticDataset dataset)
    {
        Root = root;
        Dataset = dataset;
    }

    public string Root { get; }

    public SyntheticDataset Dataset { get; }

    public FakeEmbeddingProvider Provider { get; } = new() { VectorFor = Vector };

    public static Guid Id(string key) => DeterministicGuid.Create(SyntheticDataset.IdNamespace, key);

    public static async Task<EvaluationTestFixture> CreateAsync(TestDatabase database, CancellationToken ct, int sampleSize = 2, Func<LabelRow, bool>? keepLabel = null)
    {
        var root = Directory.CreateTempSubdirectory("skillmatch-eval-fixture-").FullName;
        var syntheticDir = Path.Combine(root, "data", "synthetic", "v1");
        var evaluationDir = Path.Combine(root, "data", "evaluation", "v1");
        Directory.CreateDirectory(syntheticDir);
        Directory.CreateDirectory(evaluationDir);

        var skills = new SkillsFile(SyntheticDataset.CurrentVersion,
        [
            Skill("fx-skill-java", "Java", "Programming language", "Java SE"),
            Skill("fx-skill-spring", "Spring Boot", "Framework", "Spring"),
            Skill("fx-skill-kafka", "Apache Kafka", "Data", "Kafka"),
            Skill("fx-skill-sql", "SQL", "Data"),
        ]);
        var employees = new EmployeesFile(SyntheticDataset.CurrentVersion,
        [
            Employee(1, "Ledger services in Java with Spring Boot and Kafka event streams.", 6, "fx-skill-java", "fx-skill-spring", "fx-skill-kafka"),
            Employee(2, "Spring Boot REST services for an internal booking tool.", 4, "fx-skill-java", "fx-skill-spring"),
            Employee(3, "Java batch jobs for report generation.", 2, "fx-skill-java"),
            Employee(4, "Java consumers for Kafka topics in a logistics platform.", 8, "fx-skill-java", "fx-skill-kafka"),
            Employee(5, "SQL reporting and query tuning for finance analysts.", 5, "fx-skill-sql"),
            Employee(6, "Java data access layers with hand-written SQL.", 3, "fx-skill-java", "fx-skill-sql"),
            Employee(7, "Event-driven Java platform with Spring Boot, Kafka and SQL stores.", 10, "fx-skill-java", "fx-skill-spring", "fx-skill-kafka", "fx-skill-sql"),
            Employee(8, "Ad-hoc SQL analysis for marketing.", null, "fx-skill-sql"),
        ]);
        var projects = new ProjectsFile(SyntheticDataset.CurrentVersion,
        [
            Project("fx-dev-1", "Fixture developer tooling in Java with optional Spring Boot.", null, ["fx-skill-java"], ["fx-skill-spring"]),
            Project("fx-dev-2", "Fixture streaming pipeline writing Kafka events into SQL tables.", null, ["fx-skill-kafka", "fx-skill-sql"], []),
            Project("fx-test-1", "Fixture payments ledger in Java; Spring Boot and Kafka are a plus.", null, ["fx-skill-java"], ["fx-skill-spring", "fx-skill-kafka"]),
            Project("fx-test-2", "Fixture reporting warehouse in SQL; Java helps; three years minimum.", 3, ["fx-skill-sql"], ["fx-skill-java"]),
        ]);

        await File.WriteAllTextAsync(Path.Combine(syntheticDir, "skills.json"), JsonSerializer.Serialize(skills, SyntheticDataset.JsonOptions), ct);
        await File.WriteAllTextAsync(Path.Combine(syntheticDir, "employees.json"), JsonSerializer.Serialize(employees, SyntheticDataset.JsonOptions), ct);
        await File.WriteAllTextAsync(Path.Combine(syntheticDir, "projects.json"), JsonSerializer.Serialize(projects, SyntheticDataset.JsonOptions), ct);
        var dataset = SyntheticDataset.Load(syntheticDir);

        var split = new SplitFile(SyntheticDataset.CurrentVersion,
            [new SplitEntry("fx-dev-1", Id("fx-dev-1")), new SplitEntry("fx-dev-2", Id("fx-dev-2"))],
            [new SplitEntry("fx-test-1", Id("fx-test-1")), new SplitEntry("fx-test-2", Id("fx-test-2"))]);
        var pools = LabelPools.Compute(dataset, split);
        var sample = LabelPools.BuildSampleFile(dataset, pools, "fx-seed", sampleSize);
        var keyOf = dataset.Employees.ToDictionary(e => e.Id, e => e.Key);
        var projectKey = dataset.Projects.ToDictionary(p => p.Id, p => p.Key);
        var rows = LabelPools.RequiredLabelKeys(pools, sample)
            .Select(k =>
            {
                var grade = k.Pool == LabelPool.Eligible ? Grades[projectKey[k.ProjectId]][keyOf[k.EmployeeId]] : 0;
                return new LabelRow(dataset.Version, k.ProjectId, k.EmployeeId, k.Pool, grade, grade, "fixture rationale", LabelStatus.Reviewed,
                    "fixture", "fixture-reviewer", new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero), null);
            })
            .Where(r => keepLabel?.Invoke(r) ?? true)
            .ToList();
        var labels = new LabelsFile(LabelsFile.CurrentFormat, dataset.Version, dataset.Sha256, EligibilityRules.Version, rows);
        await File.WriteAllTextAsync(Path.Combine(evaluationDir, "split.json"), EvaluationJson.Serialize(split), ct);
        await File.WriteAllTextAsync(Path.Combine(evaluationDir, "ineligible-sample.json"), EvaluationJson.Serialize(sample), ct);
        await File.WriteAllTextAsync(Path.Combine(evaluationDir, "labels.json"), EvaluationJson.Serialize(labels), ct);

        await DomainTestSupport.ResetDomainTablesAsync(database, ct);
        await using (var db = database.CreateAppContext())
        {
            await new SeedService(db, TimeProvider.System).SeedAsync(dataset, dryRun: false, requireCanonicalSize: false, ct);
        }

        return new EvaluationTestFixture(root, dataset);
    }

    public EvaluationInputs Inputs() => EvaluationInputs.Load(Root);

    public string SplitPath => Path.Combine(Root, EvaluationInputs.SplitPath);

    public static IReadOnlyList<string> TrackedFiles =>
    [
        "data/evaluation/v1/ineligible-sample.json",
        "data/evaluation/v1/labels.json",
        "data/evaluation/v1/split.json",
        "data/synthetic/v1/employees.json",
        "data/synthetic/v1/projects.json",
        "data/synthetic/v1/skills.json",
    ];

    public EvaluationConfiguration Configuration(IDictionary<string, string?>? overrides = null)
    {
        var appsettings = Path.Combine(DomainTestSupport.RepoRoot(), "src", "backend", "SkillMatch.Api", "appsettings.json");
        var committed = new ConfigurationBuilder().AddJsonFile(appsettings).Build();
        var effective = new ConfigurationBuilder().AddJsonFile(appsettings)
            .AddInMemoryCollection(overrides ?? new Dictionary<string, string?>())
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Matching:SplitFile"] = SplitPath })
            .Build();
        return new EvaluationConfiguration(effective, committed, SplitPath);
    }

    public ServiceProvider Services(TestDatabase database)
    {
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IHostEnvironment>(new HostingEnvironment { ContentRootPath = Root, EnvironmentName = "IntegrationTest", ApplicationName = "tests" });
        services.AddSingleton<IEmbeddingProvider>(Provider); // TEST-ONLY fake, registered before the real provider's TryAdd
        services.AddSkillMatchPersistence(database.ConnectionString);
        services.AddSkillMatchEvaluation(Configuration().Effective);
        return services.BuildServiceProvider();
    }

    /// <summary>Prepares employee and development-project vectors (the stage-1 preparation step) with the fake provider.</summary>
    public static async Task PrepareVectorsAsync(IServiceProvider scope)
    {
        var result = await scope.GetRequiredService<EmbeddingService>().RefreshAsync(null, null, CancellationToken.None);
        Assert.NotNull(result.Value);
        Assert.Equal(0, result.Value!.Failed);
    }

    public static Task<FreezeProbe> ProbeAsync(IServiceProvider scope, FakeWorkingTree git, EvaluationTestFixture f) =>
        EvaluationFreezeVerifier.ProbeAsync(git, f.Inputs(), f.Configuration(), scope.GetRequiredService<SkillMatchDbContext>(),
            scope.GetRequiredService<EmbeddingService>(), scope.GetRequiredService<IEmbeddingProvider>(), TestTarget, CancellationToken.None);

    /// <summary>Builds a manifest "at C" and returns it with a consistent run-time ("at F") probe and git view.</summary>
    public async Task<(FreezeManifest Manifest, string ManifestSha, FakeWorkingTree Git, FreezeProbe RunProbe)> FreezeAsync(IServiceProvider scope)
    {
        var git = new FakeWorkingTree(ImplementationCommit, TrackedFiles);
        var atC = (await ProbeAsync(scope, git, this)) with { BuildCommit = ImplementationCommit };
        var preconditions = EvaluationFreezeVerifier.FreezePreconditions(atC, ImplementationCommit);
        Assert.True(preconditions.Count == 0, string.Join(" | ", preconditions));
        var manifest = EvaluationFreezeVerifier.BuildManifest(atC, DateTimeOffset.UtcNow);
        var sha = EvaluationFreezeVerifier.ManifestSha256(System.Text.Encoding.UTF8.GetBytes(EvaluationJson.Serialize(manifest)));
        git.Head = FreezeCommit;
        git.Changed = [FreezeManifest.RelativePath];
        var atF = (await ProbeAsync(scope, git, this)) with { BuildCommit = FreezeCommit };
        return (manifest, sha, git, atF);
    }

    public static RunIdentity Identity(string? manifestSha = null, string? reproduces = null) =>
        new(FreezeCommit, FreezeCommit, manifestSha is null ? null : ImplementationCommit, manifestSha is null ? null : FreezeCommit, manifestSha, reproduces);

    public ValueTask DisposeAsync()
    {
        if (Directory.Exists(Root))
        {
            Directory.Delete(Root, recursive: true);
        }

        return ValueTask.CompletedTask;
    }

    /// <summary>Deterministic fake vectors with distinct directions per text (TEST-ONLY).</summary>
    private static float[]? Vector(string text)
    {
        var h = text.Aggregate(17, (acc, c) => unchecked((acc * 31) + c));
        return FakeEmbeddingProvider.Direction(1, (Math.Abs(h) % 1000) / 1000f);
    }

    private static DatasetSkill Skill(string key, string name, string category, params string[] aliases) =>
        new(key, Id(key), name, category, aliases.Length == 0 ? null : aliases);

    private static DatasetEmployee Employee(int n, string experience, decimal? years, params string[] skills) =>
        new($"fx-emp-{n}", Id($"fx-emp-{n}"), $"Fixture Person {n}", "Software Engineer", null, $"Fixture summary {n}.", experience, years,
            Availability.Available, skills.Select(s => new DatasetEmployeeSkill(s)).ToList(), null);

    private static DatasetProject Project(string key, string description, decimal? minimumYears, string[] required, string[] preferred) =>
        new(key, Id(key), $"Fixture {key}", description, minimumYears, false, ProjectStatus.Active, null, null, required, preferred);
}

/// <summary>TEST-ONLY read-only git view with settable answers.</summary>
public sealed class FakeWorkingTree(string head, IReadOnlyList<string> tracked) : IWorkingTreeInspector
{
    public string Head { get; set; } = head;

    public IReadOnlyList<string> Changed { get; set; } = [];

    public IReadOnlyList<string> Dirty { get; set; } = [];

    public bool Ancestor { get; set; } = true;

    string IWorkingTreeInspector.Head() => Head;

    public string Tree(string commit) => "tree-of-" + commit;

    public bool IsAncestor(string ancestor, string descendant) => Ancestor;

    public IReadOnlyList<string> ChangedFiles(string fromCommit, string toCommit) => Changed;

    public IReadOnlyList<string> DirtyEntries() => Dirty;

    public IReadOnlyList<string> TrackedFiles() => tracked;
}
