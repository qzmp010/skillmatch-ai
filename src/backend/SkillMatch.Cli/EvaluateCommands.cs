using System.Globalization;
using System.Text;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Hosting.Internal;
using SkillMatch.Core.Evaluation;
using SkillMatch.Infrastructure.Embeddings;
using SkillMatch.Infrastructure.Evaluation;
using SkillMatch.Infrastructure.Persistence;
using SkillMatch.Infrastructure.Seeding;

namespace SkillMatch.Cli;

/// <summary>
/// <c>skillmatch evaluate ...</c> (SM-06; D86–D90). Every command targets only the guarded <c>skillmatch_eval</c>
/// database. Output never contains connection strings, secrets or individual relevance grades.
/// </summary>
public static class EvaluateCommands
{
    public static async Task<int> PrepareAsync(CliOptions options, TextWriter output, TextWriter error)
    {
        options.EnsureNoUnknown();
        var paths = RepoPaths.Find(options.Repo);
        var inputs = EvaluationInputs.Load(paths.Root);
        var (sp, _) = Build(paths);
        await using (sp)
        {
            await using var scope = sp.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<SkillMatchDbContext>();
            await EvaluationDatabaseGuard.VerifyConnectedAsync(db, EvaluationDatabaseTarget.Production, CancellationToken.None);
            var pending = (await db.Database.GetPendingMigrationsAsync()).ToList();
            await db.Database.MigrateAsync();
            output.WriteLine($"Evaluation database {EvaluationDatabaseGuard.DatabaseName}: {pending.Count} migration(s) applied.");

            var verifier = new StrictDatasetVerifier(db);
            if (await db.Employees.AnyAsync() || await db.Projects.AnyAsync() || await db.Skills.AnyAsync())
            {
                output.WriteLine("Database already contains records; verifying instead of seeding (a divergent database is never repaired).");
            }
            else
            {
                var seed = await scope.ServiceProvider.GetRequiredService<SeedService>().SeedAsync(inputs.Dataset, dryRun: false, CancellationToken.None);
                output.WriteLine($"Seeded {seed.DatasetVersion} (sha256 {seed.DatasetSha256}): employees {seed.Employees.Inserted}, projects {seed.Projects.Inserted}, skills {seed.Skills.Inserted}, aliases {seed.Aliases.Inserted}.");
            }

            var strict = await verifier.VerifyAsync(inputs.Dataset, inputs.TestProjectIds, CancellationToken.None);
            if (!PrintStrict(strict, output, error))
            {
                error.WriteLine("Stopping: strict verification failed. Nothing was repaired.");
                return 1;
            }

            var embeddings = scope.ServiceProvider.GetRequiredService<EmbeddingService>();
            var result = await embeddings.RefreshAsync(null, null, CancellationToken.None);
            if (result.Value is not { } refresh)
            {
                error.WriteLine($"error: {result.Message}");
                return 1;
            }

            output.WriteLine($"Vector preparation (employees and non-held-out projects): requested {refresh.Requested}, generated {refresh.Generated}, reused {refresh.Reused}, failed {refresh.Failed}; embed requests {refresh.GenerationRequests}, identity requests {refresh.IdentityRequests}; {refresh.ElapsedMs} ms.");
            var after = await verifier.VerifyAsync(inputs.Dataset, inputs.TestProjectIds, CancellationToken.None);
            var employees = await EvaluationVectors.EmployeeVectorsAsync(db, CancellationToken.None);
            var dev = await EvaluationVectors.ProjectVectorsAsync(db, inputs.DevProjectIds, CancellationToken.None);
            output.WriteLine($"Employee vectors {employees.Count} (valid {employees.Count(v => v.Valid)}), set sha256 {EvaluationVectors.SetSha256(employees)}.");
            output.WriteLine($"Development project vectors {dev.Count} (valid {dev.Count(v => v.Valid)}), set sha256 {EvaluationVectors.SetSha256(dev)}.");
            output.WriteLine($"Held-out project vectors: {after.HeldOutProjectVectors} (must be 0 before the formal run).");

            var report = new
            {
                format = "eval-prepare-v1",
                preparedAt = DateTimeOffset.UtcNow,
                database = EvaluationDatabaseGuard.DatabaseName,
                datasetSha256 = inputs.Dataset.Sha256,
                identity = embeddings.Identity,
                employeeVectorPreparation = new { refresh.Requested, refresh.Generated, refresh.Reused, refresh.Failed, refresh.GenerationRequests, refresh.IdentityRequests, refresh.PromptEvalCountTotal, refresh.ElapsedMs },
                employeeVectors = employees.Count,
                employeeVectorSetSha256 = EvaluationVectors.SetSha256(employees),
                devProjectVectors = dev.Select(v => EvaluationVectors.ToRecord(v, "prepared-before-run")).ToList(),
                heldOutProjectVectors = after.HeldOutProjectVectors,
                environment = EvaluationFreezeVerifier.CurrentEnvironment(),
            };
            var reportPath = Path.Combine(paths.Root, EvaluationArtifacts.RootRelative, EvaluationArtifacts.DevelopmentFolder,
                $"prepare-{DateTimeOffset.UtcNow:yyyyMMdd'T'HHmmss'Z'}.json");
            AtomicFile.WriteAllText(reportPath, EvaluationJson.Serialize(report));
            output.WriteLine($"Preparation report: {Path.GetRelativePath(paths.Root, reportPath)} (gitignored).");
            return refresh.Failed == 0 && after.Passed && after.HeldOutProjectVectors == 0 ? 0 : 1;
        }
    }

    public static async Task<int> VerifyAsync(CliOptions options, TextWriter output, TextWriter error)
    {
        options.EnsureNoUnknown();
        var paths = RepoPaths.Find(options.Repo);
        var inputs = EvaluationInputs.Load(paths.Root);
        var (sp, _) = Build(paths);
        await using (sp)
        {
            await using var scope = sp.CreateAsyncScope();
            var db = scope.ServiceProvider.GetRequiredService<SkillMatchDbContext>();
            await EvaluationDatabaseGuard.VerifyConnectedAsync(db, EvaluationDatabaseTarget.Production, CancellationToken.None);
            var strict = await new StrictDatasetVerifier(db).VerifyAsync(inputs.Dataset, inputs.TestProjectIds, CancellationToken.None);
            var ok = PrintStrict(strict, output, error);
            var status = await scope.ServiceProvider.GetRequiredService<EmbeddingService>().StatusAsync(CancellationToken.None);
            output.WriteLine($"Vectors (no Ollama call): employees current {status.Employees.Current}, stale {status.Employees.Stale}, missing {status.Employees.Missing}, invalid {status.Employees.Invalid}; non-held-out projects current {status.Projects.Current}, stale {status.Projects.Stale}, missing {status.Projects.Missing}, invalid {status.Projects.Invalid}; held-out project vectors {strict.HeldOutProjectVectors}.");
            var identity = scope.ServiceProvider.GetRequiredService<EmbeddingService>().Identity;
            var employeeVectors = await EvaluationVectors.EmployeeVectorsAsync(db, CancellationToken.None);
            var devVectors = await EvaluationVectors.ProjectVectorsAsync(db, inputs.DevProjectIds, CancellationToken.None);
            ok &= PrintVectors("Employee", employeeVectors, identity, "document", inputs.Dataset.Employees.Count, output, error);
            ok &= PrintVectors("Development project", devVectors, identity, "query", inputs.DevProjectIds.Count, output, error);
            ok &= strict.HeldOutProjectVectors == 0;
            var labelProblems = inputs.ReviewedLabelProblems();
            var report = LabelsValidator.Validate(inputs.Labels, inputs.Dataset, inputs.Split, inputs.Sample);
            output.WriteLine($"Labels ({inputs.Labels.LabelFormat}, sha256 {inputs.LabelsSha256}): {inputs.Labels.Labels.Count} rows; reviewed eligible coverage {report.Coverage.Sum(c => c.EligibleReviewed)}/{report.Coverage.Sum(c => c.EligiblePool)} across {report.Coverage.Count} test projects; reviewed ineligible sample {report.Coverage.Sum(c => c.IneligibleReviewed)}/{report.Coverage.Sum(c => c.IneligibleSampled)}. (No grades are shown.)");
            foreach (var p in labelProblems)
            {
                error.WriteLine($"  labels: {p}");
            }

            return ok && labelProblems.Count == 0 ? 0 : 1;
        }
    }

    public static async Task<int> FreezeAsync(CliOptions options, TextWriter output, TextWriter error)
    {
        var commit = options.Value("commit") ?? throw new CliUsageException("evaluate freeze needs --commit <full sha of the committed implementation>.");
        options.EnsureNoUnknown();
        var paths = RepoPaths.Find(options.Repo);
        var manifestPath = Path.Combine(paths.Root, FreezeManifest.RelativePath);
        if (File.Exists(manifestPath))
        {
            error.WriteLine($"{FreezeManifest.RelativePath} already exists. A new experiment version needs an explicit, owner-approved procedure; nothing was overwritten.");
            return 1;
        }

        var inputs = EvaluationInputs.Load(paths.Root);
        var (sp, configuration) = Build(paths);
        await using (sp)
        {
            await using var scope = sp.CreateAsyncScope();
            var git = new GitWorkingTreeInspector(paths.Root);
            var probe = await Probe(scope, git, inputs, configuration);
            var problems = EvaluationFreezeVerifier.FreezePreconditions(probe, commit);
            if (problems.Count > 0)
            {
                error.WriteLine("Freeze refused:");
                foreach (var p in problems)
                {
                    error.WriteLine($"  - {p}");
                }

                return 1;
            }

            var manifest = EvaluationFreezeVerifier.BuildManifest(probe, DateTimeOffset.UtcNow);
            AtomicFile.WriteAllText(manifestPath, EvaluationJson.Serialize(manifest));
            output.WriteLine($"Wrote {FreezeManifest.RelativePath} for implementation commit {commit}.");
            output.WriteLine($"Manifest sha256 {EvaluationFreezeVerifier.ManifestSha256(File.ReadAllBytes(manifestPath))}. Review it, then commit it alone (commit F).");
            return 0;
        }
    }

    public static async Task<int> RunAsync(CliOptions options, TextWriter output, TextWriter error)
    {
        var split = options.Value("split") ?? throw new CliUsageException("evaluate run needs --split dev|test.");
        var confirmed = options.Flag("confirm-held-out-evaluation");
        var reproduce = options.Value("reproduce");
        options.EnsureNoUnknown();
        if (split is not (EvaluationProtocol.DevSplit or EvaluationProtocol.TestSplit))
        {
            throw new CliUsageException("--split must be dev or test.");
        }

        if (split == EvaluationProtocol.DevSplit && (confirmed || reproduce is not null))
        {
            throw new CliUsageException("--confirm-held-out-evaluation and --reproduce apply only to --split test.");
        }

        var paths = RepoPaths.Find(options.Repo);
        var inputs = EvaluationInputs.Load(paths.Root);
        var (sp, configuration) = Build(paths);
        await using (sp)
        {
            await using var scope = sp.CreateAsyncScope();
            var git = new GitWorkingTreeInspector(paths.Root);
            var head = git.Head();
            var buildCommit = EvaluationFreezeVerifier.BuildCommit();
            FrozenEvaluationAuthorization? auth = null;
            RunIdentity identity;
            string kind;
            if (split == EvaluationProtocol.DevSplit)
            {
                kind = EvaluationProtocol.KindDevelopment;
                identity = new RunIdentity(head, buildCommit, null, null, null, null);
            }
            else
            {
                kind = reproduce is null ? EvaluationProtocol.KindFormal : EvaluationProtocol.KindReproduction;
                var manifestPath = Path.Combine(paths.Root, FreezeManifest.RelativePath);
                if (!File.Exists(manifestPath))
                {
                    error.WriteLine($"Refused: {FreezeManifest.RelativePath} does not exist. Held-out evaluation requires the committed freeze.");
                    return 1;
                }

                var bytes = File.ReadAllBytes(manifestPath);
                var manifest = EvaluationJson.Deserialize<FreezeManifest>(Encoding.UTF8.GetString(bytes));
                var manifestSha = EvaluationFreezeVerifier.ManifestSha256(bytes);
                IReadOnlyList<VectorRecord>? original = null;
                if (reproduce is not null)
                {
                    var previous = new EvaluationResultsReader(paths.Root).Get(reproduce);
                    if (previous is not { Kind: EvaluationProtocol.KindFormal, Status: EvaluationProtocol.StatusCompleted } || previous.Identity.ManifestSha256 != manifestSha)
                    {
                        error.WriteLine("Refused: --reproduce must name a completed formal run of this same freeze manifest.");
                        return 1;
                    }

                    original = previous.Embeddings?.ProjectVectors ?? [];
                }

                var probe = await Probe(scope, git, inputs, configuration);
                var problems = EvaluationFreezeVerifier.VerifyForRun(manifest, FreezeManifest.RelativePath, git, probe, original);
                if (problems.Count > 0)
                {
                    error.WriteLine("Held-out evaluation refused (freeze verification failed; nothing was generated or ranked):");
                    foreach (var p in problems)
                    {
                        error.WriteLine($"  - {p}");
                    }

                    return 1;
                }

                if (!confirmed)
                {
                    error.WriteLine("Refused: add --confirm-held-out-evaluation to confirm the owner-approved formal held-out run.");
                    return 1;
                }

                auth = EvaluationFreezeVerifier.Authorize(manifest, manifestSha, probe, problems, confirmed, EvaluationDatabaseTarget.Production, kind);
                identity = new RunIdentity(head, buildCommit, manifest.Implementation.Commit, head, manifestSha, reproduce);
            }

            var runId = EvaluationProtocol.NewRunId(DateTimeOffset.UtcNow, split, kind, head);
            var runner = scope.ServiceProvider.GetRequiredService<EvaluationRunner>();
            var result = await runner.RunAsync(
                new EvaluationRunRequest(split, kind, inputs, EvaluationDatabaseTarget.Production, auth, identity, EvaluationFreezeVerifier.CurrentEnvironment(), runId),
                CancellationToken.None);
            var folder = EvaluationArtifacts.Publish(paths.Root, result);
            var s = result.Summary;
            output.WriteLine($"Run {s.RunId}: {s.Status} ({s.Kind}, split {s.Split}). Artifacts: {Path.GetRelativePath(paths.Root, folder)}");
            foreach (var p in s.Projects)
            {
                output.WriteLine(string.Create(CultureInfo.InvariantCulture,
                    $"  {p.Key}: candidates {p.CandidateCount}, eligible {p.EligibleCount}, baseline tie groups {p.Strategies[0].TieGroupCount} (straddling rank 5: {p.Strategies[0].StraddlingGroups.Count}), semantic spread {(p.SemanticSpread is { } sp2 ? $"{sp2.MinS:F4}–{sp2.MaxS:F4}" : "n/a")}"));
            }

            if (s.Timing is { } t)
            {
                output.WriteLine(string.Create(CultureInfo.InvariantCulture, $"  warm baseline median {t.Baseline.MedianMs} ms (p95 {t.Baseline.P95Ms}); semantic+hybrid median {t.SemanticHybridTotal?.MedianMs} ms (p95 {t.SemanticHybridTotal?.P95Ms})."));
            }

            foreach (var f in s.Failures)
            {
                error.WriteLine($"  failure: {f}");
            }

            return s.Status == EvaluationProtocol.StatusCompleted ? 0 : 1;
        }
    }

    private static async Task<FreezeProbe> Probe(AsyncServiceScope scope, IWorkingTreeInspector git, EvaluationInputs inputs, EvaluationConfiguration configuration)
    {
        var services = scope.ServiceProvider;
        return await EvaluationFreezeVerifier.ProbeAsync(git, inputs, configuration, services.GetRequiredService<SkillMatchDbContext>(),
            services.GetRequiredService<EmbeddingService>(), services.GetRequiredService<IEmbeddingProvider>(), EvaluationDatabaseTarget.Production, CancellationToken.None);
    }

    /// <summary>Vector provenance check: count, validity, pinned identity (model, full digest, template, dimensions, role) and fingerprints.</summary>
    private static bool PrintVectors(string label, IReadOnlyList<StoredVectorInfo> vectors, SkillMatch.Core.Embeddings.EmbeddingIdentity identity, string role, int expected, TextWriter output, TextWriter error)
    {
        var identityOk = vectors.Count(v => v.ModelId == identity.ModelId && identity.DigestEquals(v.ModelDigest) && v.TemplateVersion == identity.TemplateVersion
            && v.Dimensions == identity.Dimensions && v.Role == role);
        var valid = vectors.Count(v => v.Valid);
        var distinct = vectors.Select(v => v.Fingerprint).Distinct(StringComparer.Ordinal).Count();
        output.WriteLine($"{label} vectors: {vectors.Count}/{expected}; valid {valid}; pinned identity ({identity.ModelId}, {identity.ModelDigest}, {identity.TemplateVersion}, {identity.Dimensions} dims, role {role}) {identityOk}; distinct fingerprints {distinct}; set sha256 {EvaluationVectors.SetSha256(vectors)}.");
        var ok = vectors.Count == expected && valid == expected && identityOk == expected;
        if (!ok)
        {
            error.WriteLine($"  {label} vectors do not all have the pinned identity and a valid vector.");
        }

        return ok;
    }

    private static bool PrintStrict(StrictVerificationReport strict, TextWriter output, TextWriter error)
    {
        output.WriteLine($"Strict verification: employees {strict.Employees}, projects {strict.Projects}, skills {strict.Skills}, aliases {strict.Aliases}, employee skills {strict.EmployeeSkills}, certifications {strict.Certifications}, project skills {strict.ProjectSkills}: {(strict.Passed ? "PASSED" : "FAILED")}.");
        foreach (var p in strict.Problems.Take(50))
        {
            error.WriteLine($"  - {p}");
        }

        return strict.Passed;
    }

    /// <summary>Services bound to the guarded evaluation database. The connection is derived from ConnectionStrings:SkillMatch.</summary>
    private static (ServiceProvider Services, EvaluationConfiguration Configuration) Build(RepoPaths paths)
    {
        var appsettings = Path.Combine(paths.Root, "src", "backend", "SkillMatch.Api", "appsettings.json");
        var committed = new ConfigurationBuilder().AddJsonFile(appsettings, optional: false).Build();
        var effective = new ConfigurationBuilder()
            .AddJsonFile(appsettings, optional: false)
            .AddUserSecrets(typeof(EvaluateCommands).Assembly, optional: true)
            .AddEnvironmentVariables()
            .AddInMemoryCollection(new Dictionary<string, string?> { ["Matching:SplitFile"] = paths.SplitFile })
            .Build();
        string connectionString;
        try
        {
            connectionString = EvaluationDatabaseGuard.DeriveConnectionString(effective.GetConnectionString("SkillMatch"), EvaluationDatabaseTarget.Production);
        }
        catch (EvaluationSafetyException ex)
        {
            throw new CliUsageException(ex.Message);
        }

        var services = new ServiceCollection();
        services.AddLogging();
        services.AddSingleton<IHostEnvironment>(new HostingEnvironment { ContentRootPath = paths.Root, EnvironmentName = "Cli", ApplicationName = "skillmatch" });
        services.AddSkillMatchPersistence(connectionString);
        services.AddSkillMatchEvaluation(effective);
        return (services.BuildServiceProvider(), new EvaluationConfiguration(effective, committed, paths.SplitFile));
    }
}
