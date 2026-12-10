using System.Reflection;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Npgsql;
using SkillMatch.Core.Embeddings;
using SkillMatch.Core.Evaluation;
using SkillMatch.Core.Matching;
using SkillMatch.Infrastructure.Embeddings;
using SkillMatch.Infrastructure.Persistence;

namespace SkillMatch.Infrastructure.Evaluation;

/// <summary>Effective and committed configuration, used to detect experiment-affecting overrides without printing secrets.</summary>
public sealed record EvaluationConfiguration(IConfiguration Effective, IConfiguration Committed, string ExpectedSplitFile);

/// <summary>
/// Everything observed about the current environment that the freeze records and the runner re-verifies (D86–D88).
/// Gathered read-only; the only provider call is the model-identity lookup (no embedding).
/// </summary>
public sealed record FreezeProbe(
    string Head,
    string HeadTree,
    IReadOnlyList<string> DirtyEntries,
    string BuildCommit,
    EvaluationInputs Inputs,
    IReadOnlyList<string> LabelProblems,
    IReadOnlyList<FreezeFileHash> ExperimentFiles,
    IReadOnlyList<FreezeConfigValue> EffectiveConfiguration,
    IReadOnlyList<string> ConfigurationOverrides,
    StrictVerificationReport Strict,
    string ServerVersion,
    string VectorExtensionVersion,
    EmbeddingStatusReport VectorStatus,
    IReadOnlyList<StoredVectorInfo> EmployeeVectors,
    IReadOnlyList<StoredVectorInfo> DevProjectVectors,
    IReadOnlyList<StoredVectorInfo> HeldOutProjectVectors,
    EmbeddingIdentity Identity,
    string? IdentityFailure,
    FreezeEnvironment Environment);

/// <summary>
/// Freeze creation, verification and the only factory of <see cref="FrozenEvaluationAuthorization"/> (D86–D88).
/// <list type="bullet">
/// <item>C = committed implementation; the manifest is written at C and committed alone as F.</item>
/// <item>At run time: HEAD = F, C is an ancestor of F, <c>git diff C F</c> contains exactly the manifest, the tree is clean
/// (no tracked change, no untracked non-ignored file), the build commit equals HEAD, every experiment file hash,
/// data/label/split hash, constant, effective configuration value, database check, vector set and model identity equals the manifest.</item>
/// </list>
/// </summary>
public static class EvaluationFreezeVerifier
{
    /// <summary>Tracked paths whose content can affect an evaluation (build, dependencies, migrations, Docker, configuration,
    /// backend code including the runner, dataset, taxonomy, labels, split). The frontend and tests cannot affect execution.</summary>
    public static readonly IReadOnlyList<string> ExperimentPathPrefixes =
        ["src/backend/", "data/synthetic/", "data/evaluation/", "docker/"];

    public static readonly IReadOnlyList<string> ExperimentRootFiles =
        ["Directory.Build.props", "Directory.Packages.props", "global.json", "compose.yaml", "SkillMatch.slnx", "NuGet.config", "nuget.config"];

    private static readonly string[] ExperimentSections = ["Ollama", "Embedding", "Matching"];

    public static async Task<FreezeProbe> ProbeAsync(
        IWorkingTreeInspector git,
        EvaluationInputs inputs,
        EvaluationConfiguration configuration,
        SkillMatchDbContext db,
        EmbeddingService embeddings,
        IEmbeddingProvider provider,
        EvaluationDatabaseTarget target,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(git);
        ArgumentNullException.ThrowIfNull(inputs);
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(db);
        ArgumentNullException.ThrowIfNull(embeddings);
        ArgumentNullException.ThrowIfNull(provider);
        await EvaluationDatabaseGuard.VerifyConnectedAsync(db, target, cancellationToken);

        var head = git.Head();
        var heldOut = inputs.TestProjectIds;
        var canonical = target == EvaluationDatabaseTarget.Production;
        var strict = await new StrictDatasetVerifier(db).VerifyAsync(inputs.Dataset, heldOut, requireCanonicalSize: canonical, cancellationToken);
        var (config, overrides) = Configuration(configuration);
        return new FreezeProbe(
            head,
            git.Tree(head),
            git.DirtyEntries(),
            BuildCommit(),
            inputs,
            inputs.ReviewedLabelProblems(canonical),
            ExperimentFileHashes(inputs.Root, git.TrackedFiles()),
            config,
            overrides,
            strict,
            await ScalarAsync(db, "SHOW server_version", cancellationToken),
            await ScalarAsync(db, "SELECT coalesce((SELECT extversion FROM pg_extension WHERE extname = 'vector'), 'missing')", cancellationToken),
            await embeddings.StatusAsync(cancellationToken),
            await EvaluationVectors.EmployeeVectorsAsync(db, cancellationToken),
            await EvaluationVectors.ProjectVectorsAsync(db, inputs.DevProjectIds, cancellationToken),
            await EvaluationVectors.ProjectVectorsAsync(db, heldOut, cancellationToken),
            provider.Identity,
            await provider.VerifyIdentityAsync(cancellationToken),
            CurrentEnvironment());
    }

    /// <summary>Checks required before writing a manifest at <paramref name="requestedCommit"/>.</summary>
    public static IReadOnlyList<string> FreezePreconditions(FreezeProbe p, string requestedCommit)
    {
        ArgumentNullException.ThrowIfNull(p);
        var problems = new List<string>();
        if (!string.Equals(requestedCommit, p.Head, StringComparison.Ordinal))
        {
            problems.Add($"HEAD is {p.Head}, not the requested implementation commit {requestedCommit}.");
        }

        problems.AddRange(CommonProblems(p));
        if (p.BuildCommit != p.Head)
        {
            problems.Add($"The running build is from commit {p.BuildCommit}, not HEAD {p.Head} (stale build output). Rebuild from the clean tree.");
        }

        if (p.HeldOutProjectVectors.Count > 0)
        {
            problems.Add($"{p.HeldOutProjectVectors.Count} held-out project vectors already exist; the initial formal run requires none.");
        }

        return problems;
    }

    public static FreezeManifest BuildManifest(FreezeProbe p, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(p);
        var i = p.Inputs;
        return new FreezeManifest(
            FreezeManifest.CurrentFormat,
            FreezeManifest.CurrentExperimentVersion,
            now,
            new FreezeImplementation(p.Head, p.HeadTree, p.BuildCommit, EvaluationProtocol.RunnerVersion, RankingMetrics.Version),
            new FreezeData(
                i.Dataset.Version, i.Dataset.Sha256, i.Dataset.Employees.Count, i.Dataset.Projects.Count, i.Dataset.Skills.Count,
                i.Dataset.Skills.Sum(s => s.Aliases?.Count ?? 0),
                i.Labels.LabelFormat, i.LabelsSha256,
                i.Labels.Labels.Count(r => r.Pool == LabelPool.Eligible && r.Status == LabelStatus.Reviewed),
                i.Labels.Labels.Count(r => r.Pool == LabelPool.IneligibleSample && r.Status == LabelStatus.Reviewed),
                i.SplitSha256, i.DevProjectIds, i.TestProjectIds,
                i.SampleSha256, i.Sample.Seed, i.Sample.SampleSizePerTestProject),
            ExpectedMatching(),
            new FreezeEmbedding(
                p.Identity.ModelId, p.Identity.ModelDigest, p.Identity.Dimensions, p.Identity.TemplateVersion,
                EmbeddingTemplate.DocumentPrefix, EmbeddingTemplate.QueryPrefix, Truncate: false,
                p.EmployeeVectors.Count, EvaluationVectors.SetSha256(p.EmployeeVectors),
                p.DevProjectVectors.Count, EvaluationVectors.SetSha256(p.DevProjectVectors),
                p.HeldOutProjectVectors.Count),
            ExpectedMetrics(),
            new FreezeDatabase(EvaluationDatabaseGuard.DatabaseName, p.ServerVersion, p.VectorExtensionVersion, "passed"),
            p.EffectiveConfiguration,
            p.ExperimentFiles,
            p.Environment);
    }

    /// <summary>
    /// Verifies a manifest against the current probe for a held-out run. <paramref name="originalProjectVectors"/> is null
    /// for the initial formal run (no held-out vector may exist) and holds the original run's recorded project vectors
    /// for a reproduction (all must exist, be valid and match exactly).
    /// </summary>
    public static IReadOnlyList<string> VerifyForRun(FreezeManifest m, string manifestRelativePath, IWorkingTreeInspector git, FreezeProbe p, IReadOnlyList<VectorRecord>? originalProjectVectors)
    {
        ArgumentNullException.ThrowIfNull(m);
        ArgumentNullException.ThrowIfNull(git);
        ArgumentNullException.ThrowIfNull(p);
        var problems = new List<string>();
        void Check(bool ok, string message)
        {
            if (!ok)
            {
                problems.Add(message);
            }
        }

        Check(m.Format == FreezeManifest.CurrentFormat && m.ExperimentVersion == FreezeManifest.CurrentExperimentVersion, "Manifest format or experiment version is not supported.");
        var c = m.Implementation.Commit;
        Check(!string.Equals(p.Head, c, StringComparison.Ordinal), "HEAD equals the implementation commit; the manifest must be committed alone as the freeze commit F.");
        Check(git.IsAncestor(c, p.Head), $"Implementation commit {c} is not an ancestor of HEAD.");
        var changed = git.ChangedFiles(c, p.Head);
        Check(changed.Count == 1 && changed[0] == manifestRelativePath,
            $"git diff C..HEAD must contain exactly {manifestRelativePath}; found: {(changed.Count == 0 ? "nothing" : string.Join(", ", changed.Take(10)))}.");
        Check(git.Tree(c) == m.Implementation.Tree, "The implementation commit's tree differs from the manifest.");
        Check(m.Implementation.BuildCommit == c, "The manifest was not written by a build of the implementation commit.");
        Check(m.Implementation.RunnerVersion == EvaluationProtocol.RunnerVersion && m.Implementation.MetricsVersion == RankingMetrics.Version, "Runner or metrics version differs from the manifest.");
        problems.AddRange(CommonProblems(p));
        Check(p.BuildCommit == p.Head, $"The running build is from commit {p.BuildCommit}, not HEAD {p.Head} (stale build output). Rebuild from the clean tree.");

        CompareLists(problems, "experiment file", m.ExperimentFiles.Select(f => $"{f.Path}|{f.Sha256}"), p.ExperimentFiles.Select(f => $"{f.Path}|{f.Sha256}"));
        CompareLists(problems, "effective configuration", m.EffectiveConfiguration.Select(v => $"{v.Key}={v.Value}"), p.EffectiveConfiguration.Select(v => $"{v.Key}={v.Value}"));

        var i = p.Inputs;
        var d = m.Data;
        Check(d.DatasetVersion == i.Dataset.Version && d.DatasetSha256 == i.Dataset.Sha256, "Dataset version or SHA-256 differs from the manifest.");
        Check(d.Employees == i.Dataset.Employees.Count && d.Projects == i.Dataset.Projects.Count && d.Skills == i.Dataset.Skills.Count, "Dataset counts differ from the manifest.");
        Check(d.Aliases == i.Dataset.Skills.Sum(s => s.Aliases?.Count ?? 0), "Alias count differs from the manifest.");
        Check(d.LabelsFormat == i.Labels.LabelFormat && d.LabelsSha256 == i.LabelsSha256, "labels.json differs from the manifest.");
        Check(d.SplitSha256 == i.SplitSha256 && d.DevProjectIds.SequenceEqual(i.DevProjectIds) && d.TestProjectIds.SequenceEqual(i.TestProjectIds), "split.json differs from the manifest.");
        Check(d.IneligibleSampleSha256 == i.SampleSha256 && d.IneligibleSampleSeed == i.Sample.Seed && d.IneligibleSampleSize == i.Sample.SampleSizePerTestProject, "ineligible-sample.json differs from the manifest.");
        Check(m.Matching == ExpectedMatching(), "Matching configuration (eligibility, scoring, weights, S formula or tie policy) differs from the manifest.");
        Check(m.Metrics == ExpectedMetrics(), "Metric definitions differ from the manifest.");

        var e = m.Embedding;
        Check(e.ModelId == p.Identity.ModelId && p.Identity.DigestEquals(e.ModelDigest) && e.Dimensions == p.Identity.Dimensions && e.TemplateVersion == p.Identity.TemplateVersion,
            "Configured embedding model, digest, dimensions or template differs from the manifest.");
        Check(e.DocumentPrefix == EmbeddingTemplate.DocumentPrefix && e.QueryPrefix == EmbeddingTemplate.QueryPrefix && !e.Truncate, "Embedding template prefixes differ from the manifest.");
        Check(e.EmployeeVectors == p.EmployeeVectors.Count && e.EmployeeVectorSetSha256 == EvaluationVectors.SetSha256(p.EmployeeVectors), "Employee vectors differ from the frozen set.");
        Check(e.DevProjectVectors == p.DevProjectVectors.Count && e.DevProjectVectorSetSha256 == EvaluationVectors.SetSha256(p.DevProjectVectors), "Development project vectors differ from the frozen set.");
        if (originalProjectVectors is null)
        {
            Check(p.HeldOutProjectVectors.Count == 0, $"{p.HeldOutProjectVectors.Count} held-out project vectors exist; the initial formal run requires none.");
        }
        else
        {
            var expected = originalProjectVectors.Where(v => v.EntityType == EmbeddingEntityType.Project && i.TestProjectIds.Contains(v.EntityId))
                .Select(v => $"{v.EntityId:D}|{v.InputHash}|{v.Fingerprint}");
            var actual = p.HeldOutProjectVectors.Where(v => v.Valid).Select(v => $"{v.EntityId:D}|{v.InputHash}|{v.Fingerprint}");
            CompareLists(problems, "held-out project vector (reproduction)", expected, actual);
            Check(p.HeldOutProjectVectors.Count == i.TestProjectIds.Count, "A reproduction requires every original held-out project vector.");
        }

        Check(m.Database.Name == EvaluationDatabaseGuard.DatabaseName && m.Database.StrictVerification == "passed", "Database identity in the manifest is not the verified evaluation database.");
        Check(m.Database.ServerVersion == p.ServerVersion && m.Database.VectorExtensionVersion == p.VectorExtensionVersion, "PostgreSQL or pgvector version differs from the manifest.");
        Check(m.Environment.DotnetRuntime == p.Environment.DotnetRuntime && m.Environment.Packages.SequenceEqual(p.Environment.Packages), ".NET runtime or package versions differ from the manifest.");
        return problems;
    }

    /// <summary>
    /// The only way to obtain a <see cref="FrozenEvaluationAuthorization"/>: requires zero verification problems, the
    /// operator's explicit confirmation of the formal held-out run, and binds the result to the manifest hash, both
    /// commits, the frozen test project IDs and the exact evaluation database.
    /// </summary>
    public static FrozenEvaluationAuthorization Authorize(
        FreezeManifest manifest, string manifestSha256, FreezeProbe probe, IReadOnlyList<string> verificationProblems, bool operatorConfirmed,
        EvaluationDatabaseTarget target, string kind)
    {
        ArgumentNullException.ThrowIfNull(manifest);
        ArgumentNullException.ThrowIfNull(probe);
        ArgumentNullException.ThrowIfNull(verificationProblems);
        ArgumentNullException.ThrowIfNull(target);
        if (verificationProblems.Count > 0)
        {
            throw new EvaluationSafetyException("Freeze verification failed; held-out evaluation is not authorized.");
        }

        if (!operatorConfirmed)
        {
            throw new EvaluationSafetyException("The formal held-out run was not explicitly confirmed (--confirm-held-out-evaluation).");
        }

        if (kind is not (EvaluationProtocol.KindFormal or EvaluationProtocol.KindReproduction))
        {
            throw new EvaluationSafetyException($"Unsupported run kind '{kind}'.");
        }

        return new FrozenEvaluationAuthorization(manifestSha256, manifest.Implementation.Commit, probe.Head, manifest.Data.TestProjectIds, target.Database, kind);
    }

    public static string ManifestSha256(byte[] manifestBytes) => Convert.ToHexStringLower(SHA256.HashData(manifestBytes));

    public static FreezeMatching ExpectedMatching() => new(
        EligibilityRules.Version, ScoringV1.Version, ScoringV1.RequiredWeight, ScoringV1.PreferredWeight, ScoringV1.ExperienceWeight,
        ScoringV1.DefaultTargetYears, SemanticHybridScorer.StructuredWeight, SemanticHybridScorer.SemanticWeight,
        EvaluationProtocol.SemanticFormula, EvaluationProtocol.TiePolicy);

    public static FreezeMetrics ExpectedMetrics() => new(
        RankingMetrics.Version, RankingMetrics.K, RankingMetrics.RelevantGrade, EvaluationProtocol.Gain, EvaluationProtocol.Policies,
        EvaluationProtocol.TieAwareMethod, EvaluationProtocol.WarmRepetitions, LatencyStatistics.Method);

    /// <summary>The commit embedded in this assembly by the SDK (<c>InformationalVersion</c> "+sha"), or "unknown".</summary>
    public static string BuildCommit()
    {
        var info = typeof(EvaluationFreezeVerifier).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? string.Empty;
        var plus = info.IndexOf('+', StringComparison.Ordinal);
        return plus >= 0 && info.Length - plus - 1 >= 40 ? info[(plus + 1)..(plus + 41)] : "unknown";
    }

    public static IReadOnlyList<FreezeFileHash> ExperimentFileHashes(string root, IReadOnlyList<string> trackedFiles)
    {
        ArgumentNullException.ThrowIfNull(trackedFiles);
        return trackedFiles
            .Where(IsExperimentPath)
            .Order(StringComparer.Ordinal)
            .Select(path =>
            {
                var full = Path.Combine(root, path);
                return new FreezeFileHash(path, File.Exists(full) ? EvaluationInputs.Sha256(File.ReadAllBytes(full)) : "missing");
            })
            .ToList();
    }

    public static bool IsExperimentPath(string path) =>
        path != FreezeManifest.RelativePath
        && (ExperimentRootFiles.Contains(path, StringComparer.Ordinal) || ExperimentPathPrefixes.Any(prefix => path.StartsWith(prefix, StringComparison.Ordinal)));

    /// <summary>Effective experiment-affecting configuration (Ollama, Embedding, Matching) and the keys overridden by
    /// user-secrets or environment variables. Only key names are reported for overrides; secret-like keys are skipped.</summary>
    public static (IReadOnlyList<FreezeConfigValue> Values, IReadOnlyList<string> Overrides) Configuration(EvaluationConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        var values = new List<FreezeConfigValue>();
        var overrides = new List<string>();
        foreach (var section in ExperimentSections)
        {
            var effective = Flatten(configuration.Effective.GetSection(section));
            var committed = Flatten(configuration.Committed.GetSection(section));
            foreach (var key in effective.Keys.Union(committed.Keys).Order(StringComparer.Ordinal))
            {
                if (IsSecretLike(key))
                {
                    continue;
                }

                effective.TryGetValue(key, out var e);
                committed.TryGetValue(key, out var c);
                if (key == "Matching:SplitFile")
                {
                    if (!string.Equals(Path.GetFullPath(e ?? string.Empty), Path.GetFullPath(configuration.ExpectedSplitFile), StringComparison.Ordinal))
                    {
                        overrides.Add(key);
                    }

                    values.Add(new FreezeConfigValue(key, EvaluationInputs.SplitPath));
                    continue;
                }

                if (!string.Equals(e, c, StringComparison.Ordinal))
                {
                    overrides.Add(key);
                }

                values.Add(new FreezeConfigValue(key, e));
            }
        }

        return (values, overrides);
    }

    private static List<string> CommonProblems(FreezeProbe p)
    {
        var problems = new List<string>();
        if (p.DirtyEntries.Count > 0)
        {
            problems.Add($"Working tree is not clean ({p.DirtyEntries.Count} tracked change(s) or untracked file(s)), e.g. {string.Join("; ", p.DirtyEntries.Take(5))}.");
        }

        if (p.BuildCommit == "unknown")
        {
            problems.Add("The build carries no source commit; rebuild from the repository.");
        }

        problems.AddRange(p.LabelProblems.Select(x => "labels: " + x));
        problems.AddRange(p.ConfigurationOverrides.Select(k => $"configuration key {k} is overridden by user-secrets or the environment; experiment settings must come from the committed appsettings.json."));
        problems.AddRange(p.Strict.Problems.Select(x => "evaluation database: " + x));
        problems.AddRange(p.ExperimentFiles.Where(f => f.Sha256 == "missing").Select(f => $"tracked experiment file missing on disk: {f.Path}"));
        if (p.IdentityFailure is not null)
        {
            problems.Add($"Embedding model identity could not be verified: {p.IdentityFailure}.");
        }

        var status = p.VectorStatus;
        if (status.Employees.Stale + status.Employees.Missing + status.Employees.Invalid > 0 || status.Employees.Current != p.Inputs.Dataset.Employees.Count)
        {
            problems.Add($"Employee vectors are not all current (current {status.Employees.Current}, stale {status.Employees.Stale}, missing {status.Employees.Missing}, invalid {status.Employees.Invalid}).");
        }

        if (p.DevProjectVectors.Count != p.Inputs.DevProjectIds.Count || p.DevProjectVectors.Any(v => !v.Valid) || status.Projects.Stale + status.Projects.Missing + status.Projects.Invalid > 0)
        {
            problems.Add($"Development project vectors are not all current ({p.DevProjectVectors.Count} of {p.Inputs.DevProjectIds.Count}).");
        }

        if (p.EmployeeVectors.Any(v => !v.Valid))
        {
            problems.Add("At least one employee vector is invalid.");
        }

        return problems;
    }

    private static void CompareLists(List<string> problems, string what, IEnumerable<string> expected, IEnumerable<string> actual)
    {
        var e = expected.ToHashSet(StringComparer.Ordinal);
        var a = actual.ToHashSet(StringComparer.Ordinal);
        var missing = e.Except(a).Order(StringComparer.Ordinal).ToList();
        var extra = a.Except(e).Order(StringComparer.Ordinal).ToList();
        if (missing.Count + extra.Count > 0)
        {
            problems.Add($"{what} mismatch: {missing.Count} expected entr(y/ies) not found, {extra.Count} unexpected; e.g. {string.Join("; ", missing.Concat(extra).Take(3).Select(Redact))}.");
        }
    }

    private static string Redact(string entry) => entry.Contains('=', StringComparison.Ordinal) ? entry[..entry.IndexOf('=', StringComparison.Ordinal)] : entry.Split('|')[0];

    private static Dictionary<string, string?> Flatten(IConfigurationSection section) =>
        section.AsEnumerable().Where(kv => kv.Value is not null).ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.Ordinal);

    private static bool IsSecretLike(string key) =>
        key.Contains("key", StringComparison.OrdinalIgnoreCase) || key.Contains("password", StringComparison.OrdinalIgnoreCase)
        || key.Contains("secret", StringComparison.OrdinalIgnoreCase) || key.Contains("token", StringComparison.OrdinalIgnoreCase);

    private static async Task<string> ScalarAsync(SkillMatchDbContext db, string sql, CancellationToken cancellationToken)
    {
        var connection = db.Database.GetDbConnection();
        var opened = connection.State != System.Data.ConnectionState.Open;
        if (opened)
        {
            await connection.OpenAsync(cancellationToken);
        }

        try
        {
            await using var command = connection.CreateCommand();
            command.CommandText = sql;
            return Convert.ToString(await command.ExecuteScalarAsync(cancellationToken), System.Globalization.CultureInfo.InvariantCulture) ?? string.Empty;
        }
        finally
        {
            if (opened)
            {
                await connection.CloseAsync();
            }
        }
    }

    public static FreezeEnvironment CurrentEnvironment() => new(
        RuntimeInformation.FrameworkDescription,
        RuntimeInformation.OSDescription,
        RuntimeInformation.OSArchitecture.ToString(),
        System.Environment.ProcessorCount,
        [
            Package("Microsoft.EntityFrameworkCore", typeof(DbContext).Assembly),
            Package("Npgsql", typeof(NpgsqlConnection).Assembly),
            Package("Npgsql.EntityFrameworkCore.PostgreSQL", typeof(NpgsqlDbContextOptionsBuilderExtensions).Assembly),
            Package("Pgvector", typeof(Pgvector.Vector).Assembly),
            Package("Pgvector.EntityFrameworkCore", Assembly.Load("Pgvector.EntityFrameworkCore")),
        ],
        null);

    private static FreezeConfigValue Package(string name, Assembly assembly)
    {
        var info = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion ?? assembly.GetName().Version?.ToString() ?? "unknown";
        var plus = info.IndexOf('+', StringComparison.Ordinal);
        return new FreezeConfigValue(name, plus >= 0 ? info[..plus] : info);
    }
}
