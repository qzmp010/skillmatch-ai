using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using SkillMatch.Core.Dataset;
using SkillMatch.Core.Evaluation;
using SkillMatch.Infrastructure.Embeddings;
using SkillMatch.Infrastructure.Matching;
using SkillMatch.Infrastructure.Persistence;
using SkillMatch.Infrastructure.Seeding;

namespace SkillMatch.Cli;

public static class Commands
{
    public const string Usage = """
        SkillMatch CLI — synthetic demo tooling (no destructive commands).

        Database (ConnectionStrings:SkillMatch from user-secrets or environment):
          migrate                         Apply pending EF Core migrations.
          seed [--dry-run]                Idempotent, non-destructive seed of data/synthetic/v1.
          dataset verify-db               Compare the database with the canonical dataset (exit 1 on divergence).

        Embeddings (local Ollama, pinned model from src/backend/SkillMatch.Api/appsettings.json):
          embed --status                  Count current/stale/missing/invalid vectors (no Ollama call).
          embed --stale                   Generate missing or stale vectors for non-archived employees and
                                          non-held-out projects. Held-out project vectors are never generated.

        Files only:
          dataset validate                Validate data/synthetic/v1 and print its SHA-256.
          labels pools [--seed S] [--size N]
                                          Compute eligibility-v1 pools and write ineligible-sample.json.
          labels validate                 Check labels.json coverage/format against the current dataset.
          labels export-review [--out F]  Blind independent-review CSV (default owner workflow).
          labels import-review --file F --reviewer NAME [--dry-run]
                                          Validate the whole CSV, then atomically update labels.json.
          labels export-comparison [--out F]
                                          Post-review comparison CSV (proposed vs owner grades).

        Evaluation (SM-06; isolated database skillmatch_eval, derived from ConnectionStrings:SkillMatch):
          evaluate db prepare             Migrate and seed skillmatch_eval (refuses a divergent database; never repairs),
                                          verify it strictly, and prepare employee + development-project vectors.
          evaluate db verify              Strict database verification, vector status and label coverage counts.
          evaluate freeze --commit <sha>  Write data/evaluation/v1/freeze-manifest.json at the clean committed
                                          implementation (commit it alone afterwards). Separate owner approval.
          evaluate run --split dev        Development smoke run (unlabeled; artifacts/evaluation/dev/, gitignored).
          evaluate run --split test --confirm-held-out-evaluation [--reproduce <run-id>]
                                          Freeze-gated held-out evaluation. Separate owner approval.

        Global: --repo <path> (repository root; default: search upward for SkillMatch.slnx)
        """;

    public static async Task<int> RunAsync(string[] args, TextWriter output, TextWriter error)
    {
        ArgumentNullException.ThrowIfNull(args);
        var options = CliOptions.Parse(args);
        var command = string.Join(' ', options.Positionals);
        return command switch
        {
            "" or "help" => Print(output, Usage, 0),
            "migrate" => await MigrateAsync(options, output),
            "seed" => await SeedAsync(options, output, error),
            "dataset validate" => DatasetValidate(options, output, error),
            "dataset verify-db" => await VerifyDbAsync(options, output),
            "embed" => await EmbedAsync(options, output, error),
            "labels pools" => LabelsPools(options, output, error),
            "labels validate" => LabelsValidate(options, output, error),
            "labels export-review" => ExportReview(options, output),
            "labels import-review" => ImportReview(options, output, error),
            "labels export-comparison" => ExportComparison(options, output),
            "evaluate db prepare" => await EvaluateCommands.PrepareAsync(options, output, error),
            "evaluate db verify" => await EvaluateCommands.VerifyAsync(options, output, error),
            "evaluate freeze" => await EvaluateCommands.FreezeAsync(options, output, error),
            "evaluate run" => await EvaluateCommands.RunAsync(options, output, error),
            _ => throw new CliUsageException($"Unknown command '{command}'."),
        };
    }

    /// <summary>Ordinary commands never operate on the isolated evaluation database (D87); use `evaluate ...`.</summary>
    private static void RejectEvaluationDatabase(string connectionString)
    {
        try
        {
            SkillMatch.Infrastructure.Evaluation.EvaluationDatabaseGuard.RejectForOrdinaryUse(connectionString);
        }
        catch (SkillMatch.Infrastructure.Evaluation.EvaluationSafetyException ex)
        {
            throw new CliUsageException(ex.Message);
        }
    }

    private static int Print(TextWriter w, string text, int code)
    {
        w.WriteLine(text);
        return code;
    }

    private static ServiceProvider BuildServices()
    {
        var configuration = new ConfigurationBuilder()
            .AddUserSecrets(typeof(Commands).Assembly, optional: true)
            .AddEnvironmentVariables()
            .Build();
        var connectionString = configuration.GetConnectionString("SkillMatch");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new CliUsageException("ConnectionStrings:SkillMatch is not configured (dotnet user-secrets; see README).");
        }

        RejectEvaluationDatabase(connectionString);
        var services = new ServiceCollection();
        services.AddSkillMatchPersistence(connectionString);
        return services.BuildServiceProvider();
    }

    private static ServiceProvider BuildEmbeddingServices(RepoPaths paths)
    {
        var configuration = new ConfigurationBuilder()
            .AddJsonFile(Path.Combine(paths.Root, "src", "backend", "SkillMatch.Api", "appsettings.json"), optional: false)
            .AddUserSecrets(typeof(Commands).Assembly, optional: true)
            .AddEnvironmentVariables()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Matching:SplitFile"] = paths.SplitFile })
            .Build();
        var connectionString = configuration.GetConnectionString("SkillMatch");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new CliUsageException("ConnectionStrings:SkillMatch is not configured (dotnet user-secrets; see README).");
        }

        RejectEvaluationDatabase(connectionString);
        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IHostEnvironment>(new HostingEnvironment { ContentRootPath = paths.Root, EnvironmentName = "Cli", ApplicationName = "skillmatch" });
        services.AddSkillMatchPersistence(connectionString);
        services.AddSkillMatchMatching(configuration);
        return services.BuildServiceProvider();
    }

    private static async Task<int> EmbedAsync(CliOptions options, TextWriter output, TextWriter error)
    {
        var stale = options.Flag("stale");
        var status = options.Flag("status");
        options.EnsureNoUnknown();
        if (stale == status)
        {
            throw new CliUsageException("Use exactly one of --stale or --status.");
        }

        var paths = RepoPaths.Find(options.Repo);
        await using var sp = BuildEmbeddingServices(paths);
        await using var scope = sp.CreateAsyncScope();
        var service = scope.ServiceProvider.GetRequiredService<EmbeddingService>();
        var id = service.Identity;
        output.WriteLine($"Embedding identity: {id.ModelId} {id.ModelDigest} {id.TemplateVersion} dims {id.Dimensions}");
        if (status)
        {
            var report = await service.StatusAsync(CancellationToken.None);
            output.WriteLine($"  employees: current {report.Employees.Current}, stale {report.Employees.Stale}, missing {report.Employees.Missing}, invalid {report.Employees.Invalid}");
            output.WriteLine($"  projects:  current {report.Projects.Current}, stale {report.Projects.Stale}, missing {report.Projects.Missing}, invalid {report.Projects.Invalid}");
            output.WriteLine($"  held-out projects excluded (never embedded before the freeze): {report.HeldOutProjectsExcluded}");
            return 0;
        }

        var result = await service.RefreshAsync(null, null, CancellationToken.None);
        if (result.Value is not { } refresh)
        {
            error.WriteLine($"error: {result.Message}");
            return 1;
        }

        output.WriteLine($"  requested {refresh.Requested}: generated {refresh.Generated}, reused {refresh.Reused}, failed {refresh.Failed}");
        output.WriteLine($"  provider requests: embed {refresh.GenerationRequests}, identity {refresh.IdentityRequests}; prompt_eval_count total {refresh.PromptEvalCountTotal?.ToString(CultureInfo.InvariantCulture) ?? "n/a"}; {refresh.ElapsedMs} ms");
        foreach (var failure in refresh.Results.Where(r => r.Status == "failed"))
        {
            output.WriteLine($"  failed {failure.EntityType} {failure.EntityId}: {failure.ErrorCategory}");
        }

        return refresh.Failed == 0 ? 0 : 1;
    }

    private static async Task<int> MigrateAsync(CliOptions options, TextWriter output)
    {
        options.EnsureNoUnknown();
        await using var sp = BuildServices();
        await using var scope = sp.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SkillMatchDbContext>();
        var pending = (await db.Database.GetPendingMigrationsAsync()).ToList();
        output.WriteLine($"Database: {db.Database.GetDbConnection().Database}. Pending migrations: {(pending.Count == 0 ? "none" : string.Join(", ", pending))}.");
        await db.Database.MigrateAsync();
        output.WriteLine("Migrations applied.");
        return 0;
    }

    private static async Task<int> SeedAsync(CliOptions options, TextWriter output, TextWriter error)
    {
        var dryRun = options.Flag("dry-run");
        options.EnsureNoUnknown();
        var paths = RepoPaths.Find(options.Repo);
        var dataset = SyntheticDataset.Load(paths.SyntheticDir);
        await using var sp = BuildServices();
        await using var scope = sp.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<SkillMatchDbContext>();
        if ((await db.Database.GetPendingMigrationsAsync()).Any())
        {
            error.WriteLine("Pending migrations exist. Run `skillmatch migrate` first.");
            return 1;
        }

        try
        {
            var report = await scope.ServiceProvider.GetRequiredService<SeedService>().SeedAsync(dataset, dryRun, CancellationToken.None);
            output.WriteLine($"Seed {(dryRun ? "DRY RUN (rolled back)" : "committed")} — database {db.Database.GetDbConnection().Database}, dataset {report.DatasetVersion} sha256 {report.DatasetSha256}");
            output.WriteLine("            inserted  unchanged  skipped(modified)");
            foreach (var (name, c) in new[] { ("skills", report.Skills), ("aliases", report.Aliases), ("employees", report.Employees), ("projects", report.Projects) })
            {
                output.WriteLine($"  {name,-9} {c.Inserted,9} {c.Unchanged,10} {c.SkippedModified,18}");
            }

            foreach (var s in report.Skipped)
            {
                output.WriteLine($"  skipped: {s}");
            }

            if (report.Skipped.Count > 0)
            {
                output.WriteLine("Locally modified records were not overwritten. The database differs from the canonical dataset; see `dataset verify-db`.");
            }

            return 0;
        }
        catch (SeedException ex)
        {
            error.WriteLine(ex.Message);
            return 1;
        }
    }

    private static int DatasetValidate(CliOptions options, TextWriter output, TextWriter error)
    {
        options.EnsureNoUnknown();
        var paths = RepoPaths.Find(options.Repo);
        var dataset = SyntheticDataset.Load(paths.SyntheticDir);
        var problems = DatasetValidator.Validate(dataset, DateTime.UtcNow.Year).ToList();
        var split = LoadSplit(paths);
        problems.AddRange(LabelsValidator.ValidateSplit(split, dataset));
        output.WriteLine($"Dataset {dataset.Version} sha256 {dataset.Sha256}");
        output.WriteLine($"  skills {dataset.Skills.Count} (aliases {dataset.Skills.Sum(s => s.Aliases?.Count ?? 0)}), employees {dataset.Employees.Count}, projects {dataset.Projects.Count} (dev {split.Dev.Count}, test {split.Test.Count})");
        return Report(problems, output, error);
    }

    private static async Task<int> VerifyDbAsync(CliOptions options, TextWriter output)
    {
        options.EnsureNoUnknown();
        var paths = RepoPaths.Find(options.Repo);
        var dataset = SyntheticDataset.Load(paths.SyntheticDir);
        await using var sp = BuildServices();
        await using var scope = sp.CreateAsyncScope();
        var report = await scope.ServiceProvider.GetRequiredService<DatasetVerifier>().VerifyAsync(dataset, CancellationToken.None);
        output.WriteLine($"Dataset {report.DatasetVersion} sha256 {report.DatasetSha256}: checked {report.SkillsChecked} skills, {report.EmployeesChecked} employees, {report.ProjectsChecked} projects.");
        foreach (var d in report.Divergences)
        {
            output.WriteLine($"  {d.EntityType} {d.Key} ({d.Id}): {d.Problem}");
        }

        output.WriteLine($"  extra active non-dataset records: employees {report.ExtraActiveEmployees}, projects {report.ExtraActiveProjects}");
        output.WriteLine(report.Matches
            ? "MATCH: the database content equals the canonical dataset."
            : "DIVERGED: the database differs from the canonical dataset. Do not evaluate it against these labels (use a freshly seeded database).");
        return report.Matches ? 0 : 1;
    }

    private static int LabelsPools(CliOptions options, TextWriter output, TextWriter error)
    {
        var seed = options.Value("seed") ?? LabelPools.DefaultSeed;
        var sizeText = options.Value("size");
        options.EnsureNoUnknown();
        var size = sizeText is null ? LabelPools.DefaultSampleSize : int.Parse(sizeText, CultureInfo.InvariantCulture);
        var paths = RepoPaths.Find(options.Repo);
        var dataset = SyntheticDataset.Load(paths.SyntheticDir);
        var problems = DatasetValidator.Validate(dataset, DateTime.UtcNow.Year).ToList();
        var split = LoadSplit(paths);
        problems.AddRange(LabelsValidator.ValidateSplit(split, dataset));
        if (problems.Count > 0)
        {
            return Report(problems, output, error);
        }

        var pools = LabelPools.Compute(dataset, split);
        var sample = LabelPools.BuildSampleFile(dataset, pools, seed, size);
        AtomicFile.WriteAllText(paths.SampleFile, EvaluationJson.Serialize(sample));
        output.WriteLine($"eligibility-v1 pools for {dataset.Version} (no scores, no ranking). Wrote {Path.GetRelativePath(paths.Root, paths.SampleFile)} (seed '{seed}', up to {size} per test project).");
        output.WriteLine("  split project                eligible ineligible sampled  missingReq expUnknown expBelow notAvailable");
        foreach (var p in sample.Projects.OrderBy(p => p.Split, StringComparer.Ordinal).ThenBy(p => p.ProjectKey, StringComparer.Ordinal))
        {
            var g = p.ExcludedByGate;
            output.WriteLine($"  {p.Split,-5} {p.ProjectKey,-22} {p.EligibleCount,8} {p.IneligibleCount,10} {p.SampledIneligibleEmployeeIds.Count,7} {g.MissingRequiredSkill,11} {g.ExperienceUnknown,10} {g.ExperienceBelowMinimum,8} {g.AvailabilityNotAvailable,12}");
        }

        var test = sample.Projects.Where(p => p.Split == "test").ToList();
        output.WriteLine($"Test projects: {test.Sum(p => p.EligibleCount)} eligible pairs + {test.Sum(p => p.SampledIneligibleEmployeeIds.Count)} sampled ineligible pairs = {test.Sum(p => p.EligibleCount + p.SampledIneligibleEmployeeIds.Count)} judgments required.");
        return 0;
    }

    private static int LabelsValidate(CliOptions options, TextWriter output, TextWriter error)
    {
        options.EnsureNoUnknown();
        var (paths, dataset, split, labels) = LoadLabelContext(options);
        var sample = EvaluationJson.Deserialize<IneligibleSampleFile>(File.ReadAllText(paths.SampleFile));
        var report = LabelsValidator.Validate(labels, dataset, split, sample);
        output.WriteLine($"labels.json: {labels.Labels.Count} rows for {labels.DatasetVersion} ({labels.LabelFormat}).");
        output.WriteLine("  project                eligiblePool labeled reviewed | ineligibleSampled reviewed");
        foreach (var c in report.Coverage)
        {
            output.WriteLine($"  {c.ProjectKey,-22} {c.EligiblePool,12} {c.EligibleLabeled,7} {c.EligibleReviewed,8} | {c.IneligibleSampled,17} {c.IneligibleReviewed,8}");
        }

        var reviewed = labels.Labels.Count(l => l.Status == LabelStatus.Reviewed);
        output.WriteLine($"Status: {reviewed} reviewed, {labels.Labels.Count - reviewed} provisional (unreviewed). Eligible reviewed coverage: {report.Coverage.Sum(c => c.EligibleReviewed)}/{report.Coverage.Sum(c => c.EligiblePool)}.");
        return Report(report.Problems, output, error);
    }

    private static int ExportReview(CliOptions options, TextWriter output)
    {
        var outPath = options.Value("out");
        options.EnsureNoUnknown();
        var (paths, dataset, split, labels) = LoadLabelContext(options);
        var rows = ReviewWorkflow.BuildReviewRows(dataset, split, labels);
        var target = outPath ?? paths.ReviewCsv;
        AtomicFile.WriteAllText(target, Csv.Write(rows), utf8Bom: true);
        output.WriteLine($"Wrote {rows.Count - 1} rows to {target}");
        output.WriteLine("Blind review export: no proposed grades, AI rationales, scores or positions. Edit only ownerGrade (0–3), reviewStatus (pending|reviewed) and reviewerNotes.");
        return 0;
    }

    private static int ImportReview(CliOptions options, TextWriter output, TextWriter error)
    {
        var file = options.Value("file") ?? throw new CliUsageException("--file is required.");
        var reviewer = options.Value("reviewer") ?? throw new CliUsageException("--reviewer is required.");
        var dryRun = options.Flag("dry-run");
        options.EnsureNoUnknown();
        var (paths, dataset, split, labels) = LoadLabelContext(options);
        var result = ReviewWorkflow.Import(File.ReadAllText(file), dataset, split, labels, reviewer, DateTimeOffset.UtcNow);
        if (!result.Success)
        {
            error.WriteLine($"Import rejected; labels.json was not changed. {result.Errors.Count} problem(s):");
            foreach (var e in result.Errors.Take(50))
            {
                error.WriteLine($"  - {e}");
            }

            return 1;
        }

        output.WriteLine($"{result.Rows} rows: {result.Reviewed} reviewed, {result.Pending} pending; {result.Changed} changed, {result.Unchanged} unchanged; owner grade differs from proposal on {result.OwnerDiffersFromProposal} reviewed rows.");
        if (dryRun)
        {
            output.WriteLine("Dry run: labels.json was not changed.");
        }
        else if (result.Changed == 0)
        {
            output.WriteLine("No changes; labels.json left untouched.");
        }
        else
        {
            AtomicFile.WriteAllText(paths.LabelsFile, EvaluationJson.Serialize(result.Updated!));
            output.WriteLine($"Updated {Path.GetRelativePath(paths.Root, paths.LabelsFile)} atomically.");
        }

        return 0;
    }

    private static int ExportComparison(CliOptions options, TextWriter output)
    {
        var outPath = options.Value("out");
        options.EnsureNoUnknown();
        var (paths, dataset, split, labels) = LoadLabelContext(options);
        var rows = ReviewWorkflow.BuildComparisonRows(dataset, split, labels);
        var target = outPath ?? paths.ComparisonCsv;
        AtomicFile.WriteAllText(target, Csv.Write(rows), utf8Bom: true);
        var pending = labels.Labels.Count(l => l.Status != LabelStatus.Reviewed);
        output.WriteLine($"Wrote {rows.Count - 1} rows to {target}");
        if (pending > 0)
        {
            output.WriteLine($"WARNING: {pending} labels are still pending. This file shows Claude's proposed grades and rationales; open it only after finishing the independent review.");
        }

        return 0;
    }

    private static SplitFile LoadSplit(RepoPaths paths) => EvaluationJson.Deserialize<SplitFile>(File.ReadAllText(paths.SplitFile));

    private static (RepoPaths, SyntheticDataset, SplitFile, LabelsFile) LoadLabelContext(CliOptions options)
    {
        var paths = RepoPaths.Find(options.Repo);
        var dataset = SyntheticDataset.Load(paths.SyntheticDir);
        var split = LoadSplit(paths);
        var labels = EvaluationJson.Deserialize<LabelsFile>(File.ReadAllText(paths.LabelsFile));
        return (paths, dataset, split, labels);
    }

    private static int Report(IReadOnlyCollection<string> problems, TextWriter output, TextWriter error)
    {
        if (problems.Count == 0)
        {
            output.WriteLine("OK");
            return 0;
        }

        error.WriteLine($"FAILED: {problems.Count} problem(s):");
        foreach (var p in problems)
        {
            error.WriteLine($"  - {p}");
        }

        return 1;
    }
}
