using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using SkillMatch.Core.Evaluation;
using SkillMatch.Infrastructure.Embeddings;
using SkillMatch.Infrastructure.Evaluation;
using SkillMatch.Infrastructure.Matching;
using SkillMatch.Infrastructure.Persistence;
using SkillMatch.IntegrationTests.Infrastructure;

namespace SkillMatch.IntegrationTests.Evaluation;

/// <summary>
/// SM-06 runner, freeze verification and held-out authorization on the guarded skillmatch_test database with an
/// independent fixture dataset and a TEST-ONLY fake embedding provider. No canonical held-out project is ranked.
/// </summary>
[Collection(TestDatabaseDefinition.Name)]
public sealed class EvaluationRunnerTests(TestDatabase database)
{
    private static double D(int rank) => 1 / Math.Log2(rank + 1);

    private static EvaluationRunRequest Request(EvaluationTestFixture f, string split, string kind, FrozenEvaluationAuthorization? auth, string? manifestSha = null, string? reproduces = null) =>
        new(split, kind, f.Inputs(), EvaluationTestFixture.TestTarget, auth, EvaluationTestFixture.Identity(manifestSha, reproduces),
            EvaluationFreezeVerifier.CurrentEnvironment(), EvaluationProtocol.NewRunId(DateTimeOffset.UtcNow, split, kind, EvaluationTestFixture.FreezeCommit), WarmRepetitions: 2);

    [Fact]
    public async Task Ordinary_paths_refuse_held_out_projects_including_baseline_only()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var f = await EvaluationTestFixture.CreateAsync(database, ct);
        await using var sp = f.Services(database);
        await using var scope = sp.CreateAsyncScope();
        var matching = scope.ServiceProvider.GetRequiredService<MatchingService>();
        var heldOut = EvaluationTestFixture.Id("fx-test-1");
        await Assert.ThrowsAsync<InvalidOperationException>(() => matching.ComputeAsync(heldOut, includeSemantic: false, ct));
        await Assert.ThrowsAsync<InvalidOperationException>(() => matching.ComputeAsync(heldOut, includeSemantic: true, ct));
        var embeddings = scope.ServiceProvider.GetRequiredService<EmbeddingService>();
        await Assert.ThrowsAsync<InvalidOperationException>(() => embeddings.EnsureCurrentAsync(new EmbeddingTargets([], [heldOut]), ct));
        var refresh = await embeddings.RefreshAsync(EmbeddingEntityType.Project, heldOut, ct);
        Assert.Equal(MatchErrorCodes.HeldOutProjectLocked, refresh.Code);

        // An authorization for another project or another database does not open this project.
        var other = new FrozenEvaluationAuthorization("sha", "c", "f", [EvaluationTestFixture.Id("fx-test-2")], TestDatabaseGuard.RequiredDatabase, EvaluationProtocol.KindFormal);
        await Assert.ThrowsAsync<InvalidOperationException>(() => matching.ComputeAsync(heldOut, includeSemantic: false, other, ct));
        var wrongDb = new FrozenEvaluationAuthorization("sha", "c", "f", [heldOut], "skillmatch_eval", EvaluationProtocol.KindFormal);
        await Assert.ThrowsAsync<InvalidOperationException>(() => matching.ComputeAsync(heldOut, includeSemantic: false, wrongDb, ct));
        await Assert.ThrowsAsync<InvalidOperationException>(() => embeddings.EnsureCurrentAsync(new EmbeddingTargets([], [heldOut]), wrongDb, ct));
        await using var db = database.CreateAppContext();
        Assert.Equal(0, await db.ProjectEmbeddings.CountAsync(ct));
        Assert.Equal(0, f.Provider.GenerationRequests);
    }

    [Fact]
    public void Authorization_has_no_public_constructor_and_the_api_cannot_resolve_the_runner()
    {
        Assert.Empty(typeof(FrozenEvaluationAuthorization).GetConstructors());
        using var factory = DomainTestSupport.CreateFactory(database);
        Assert.Null(factory.Services.GetService<EvaluationRunner>());
    }

    [Fact]
    public async Task Development_run_is_unlabeled_creates_no_held_out_vector_and_is_reproducible()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var f = await EvaluationTestFixture.CreateAsync(database, ct);
        await using var sp = f.Services(database);
        await using var scope = sp.CreateAsyncScope();
        await EvaluationTestFixture.PrepareVectorsAsync(scope.ServiceProvider);
        var runner = scope.ServiceProvider.GetRequiredService<EvaluationRunner>();

        var first = await runner.RunAsync(Request(f, EvaluationProtocol.DevSplit, EvaluationProtocol.KindDevelopment, null), ct);
        var second = await runner.RunAsync(Request(f, EvaluationProtocol.DevSplit, EvaluationProtocol.KindDevelopment, null), ct);
        Assert.Equal(EvaluationProtocol.StatusCompleted, first.Summary.Status);
        Assert.Empty(first.Summary.Failures);
        Assert.Null(first.Summary.Aggregate);
        Assert.All(first.Summary.Projects, p =>
        {
            Assert.False(p.InPrimaryMetrics);
            Assert.All(p.Strategies, s => Assert.Null(s.Deterministic));
        });
        Assert.Equal(first.Summary.RankingsSha256, second.Summary.RankingsSha256);
        var timing = first.Summary.Timing!;
        Assert.Empty(timing.ColdQueryGeneration);
        Assert.Equal((2, 4), (timing.Baseline.Projects, timing.Baseline.Samples)); // 2 dev projects × 2 warm repetitions
        Assert.Equal((2, 4), (timing.SemanticHybridTotal!.Projects, timing.SemanticHybridTotal.Samples));
        Assert.Equal(timing.SemanticHybridTotal.Projects, timing.BaselineMatched!.Projects);
        await using var db = database.CreateAppContext();
        Assert.Equal(0, await db.ProjectEmbeddings.CountAsync(e => f.Inputs().TestProjectIds.Contains(e.ProjectId), ct));

        // Atomic publication; never overwritten.
        var folder = EvaluationArtifacts.Publish(f.Root, first);
        Assert.True(File.Exists(Path.Combine(folder, "summary.json")));
        Assert.Contains(Path.Combine("artifacts", "evaluation", "dev"), folder, StringComparison.Ordinal);
        Assert.Throws<EvaluationSafetyException>(() => EvaluationArtifacts.Publish(f.Root, first));
        Assert.Empty(Directory.GetDirectories(Path.GetDirectoryName(folder)!, ".staging-*"));
        Assert.Equal(first.Summary.RunId, new EvaluationResultsReader(f.Root).List().Single().RunId);
    }

    [Fact]
    public async Task Formal_run_after_verified_freeze_computes_hand_checkable_metrics_and_a_reproduction_matches()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var f = await EvaluationTestFixture.CreateAsync(database, ct);
        await using var sp = f.Services(database);
        await using var scope = sp.CreateAsyncScope();
        await EvaluationTestFixture.PrepareVectorsAsync(scope.ServiceProvider);
        var (manifest, sha, git, probe) = await f.FreezeAsync(scope.ServiceProvider);
        var problems = EvaluationFreezeVerifier.VerifyForRun(manifest, FreezeManifest.RelativePath, git, probe, null);
        Assert.Empty(problems);
        Assert.Throws<EvaluationSafetyException>(() => EvaluationFreezeVerifier.Authorize(manifest, sha, probe, problems, operatorConfirmed: false, EvaluationTestFixture.TestTarget, EvaluationProtocol.KindFormal));
        var auth = EvaluationFreezeVerifier.Authorize(manifest, sha, probe, problems, operatorConfirmed: true, EvaluationTestFixture.TestTarget, EvaluationProtocol.KindFormal);

        var runner = scope.ServiceProvider.GetRequiredService<EvaluationRunner>();
        var result = await runner.RunAsync(Request(f, EvaluationProtocol.TestSplit, EvaluationProtocol.KindFormal, auth, sha), ct);
        var s = result.Summary;
        Assert.Equal(EvaluationProtocol.StatusCompleted, s.Status);
        Assert.Empty(s.Failures);
        Assert.Equal(2, s.Aggregate!.PrimaryProjects);
        Assert.Equal(0, s.Aggregate.RequiredSkillViolations);
        Assert.Equal(2, s.Timing!.ColdQueryGeneration.Count);
        Assert.All(s.Timing.ColdQueryGeneration, c => Assert.True(c.GenerationRequests >= 1));
        Assert.Equal(2, s.Embeddings!.ProjectVectors.Count(v => v.Origin == "generated-in-run"));

        // fx-test-1, hand calculation: B = .45 + .40·P + .15·E. Emp1 and emp7 tie at 1.00 (ranks 1–2), then emp4 .80,
        // emp2 .77, emp6 .54, emp3 .51. Grades: emp1 3, emp7 2, emp4 1, emp2 2, emp6 0, emp3 3.
        var t1 = s.Projects.Single(p => p.Key == "fx-test-1");
        var b1 = t1.Strategies.Single(x => x.Strategy == "baseline");
        Assert.Equal(6, t1.EligibleCount);
        Assert.Equal(new[] { "fx-emp-4", "fx-emp-2", "fx-emp-6" }.Select(EvaluationTestFixture.Id), b1.TopK.Skip(2));
        Assert.Equal(1, b1.TieGroupCount);
        Assert.Empty(b1.StraddlingGroups);
        Assert.Equal(0.6, b1.Deterministic!.PrecisionAtK, 12);
        Assert.Equal(0.75, b1.Deterministic.RecallAtK!.Value, 12);
        var idcg = (7 * D(1)) + (7 * D(2)) + (3 * D(3)) + (3 * D(4)) + (1 * D(5));
        var expectedDcg = (5 * (D(1) + D(2))) + (1 * D(3)) + (3 * D(4));
        Assert.Equal(expectedDcg / idcg, b1.Expected!.NdcgAtK!.Value, 12);

        // fx-test-2: minimum 3 years ⇒ E = 1 for every eligible candidate (saturated); emp8 (unknown years) excluded.
        var t2 = s.Projects.Single(p => p.Key == "fx-test-2");
        Assert.True(t2.ExperienceSaturated);
        Assert.Equal(3, t2.EligibleCount);
        Assert.Equal(0.4, t2.Strategies.Single(x => x.Strategy == "baseline").Deterministic!.PrecisionAtK, 12); // 2 relevant / 5
        Assert.All(s.Projects, p => Assert.All(p.Strategies, x => Assert.Equal(p.EligibleCount > 5 ? 5 : p.EligibleCount, x.TopK.Count)));
        Assert.All(s.Projects, p => Assert.Equal(p.IneligibleSample!.Sampled, p.IneligibleSample.StillIneligible));

        // Reproduction: reuses the verified frozen vectors, generates nothing, and yields identical ranking contents.
        var reproProbe = (await EvaluationTestFixture.ProbeAsync(scope.ServiceProvider, git, f)) with { BuildCommit = EvaluationTestFixture.FreezeCommit };
        var reproProblems = EvaluationFreezeVerifier.VerifyForRun(manifest, FreezeManifest.RelativePath, git, reproProbe, s.Embeddings.ProjectVectors);
        Assert.Empty(reproProblems);
        Assert.NotEmpty(EvaluationFreezeVerifier.VerifyForRun(manifest, FreezeManifest.RelativePath, git, reproProbe, null)); // initial run now impossible
        var reproAuth = EvaluationFreezeVerifier.Authorize(manifest, sha, reproProbe, reproProblems, true, EvaluationTestFixture.TestTarget, EvaluationProtocol.KindReproduction);
        var generationBefore = f.Provider.GenerationRequests;
        var repro = await runner.RunAsync(Request(f, EvaluationProtocol.TestSplit, EvaluationProtocol.KindReproduction, reproAuth, sha, s.RunId), ct);
        Assert.Equal(EvaluationProtocol.StatusCompleted, repro.Summary.Status);
        Assert.Equal(generationBefore, f.Provider.GenerationRequests);
        Assert.Equal(s.RankingsSha256, repro.Summary.RankingsSha256);
        Assert.All(repro.Summary.Embeddings!.ProjectVectors.Where(v => f.Inputs().TestProjectIds.Contains(v.EntityId)), v => Assert.Equal("reused-verified-frozen", v.Origin));
    }

    [Fact]
    public async Task Freeze_verification_rejects_every_integrity_mismatch()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var f = await EvaluationTestFixture.CreateAsync(database, ct);
        await using var sp = f.Services(database);
        await using var scope = sp.CreateAsyncScope();
        await EvaluationTestFixture.PrepareVectorsAsync(scope.ServiceProvider);
        var (manifest, _, git, probe) = await f.FreezeAsync(scope.ServiceProvider);
        IReadOnlyList<string> Verify(FreezeManifest m, FreezeProbe p) => EvaluationFreezeVerifier.VerifyForRun(m, FreezeManifest.RelativePath, git, p, null);
        Assert.Empty(Verify(manifest, probe));

        Assert.Contains(Verify(manifest, probe with { BuildCommit = EvaluationTestFixture.ImplementationCommit }), p => p.Contains("stale build", StringComparison.Ordinal));
        Assert.Contains(Verify(manifest, probe with { Head = EvaluationTestFixture.ImplementationCommit, BuildCommit = EvaluationTestFixture.ImplementationCommit }), p => p.Contains("committed alone", StringComparison.Ordinal));
        Assert.Contains(Verify(manifest, probe with { DirtyEntries = ["?? src/backend/new.cs"] }), p => p.Contains("not clean", StringComparison.Ordinal));
        Assert.Contains(Verify(manifest with { Matching = manifest.Matching with { StructuredWeight = 0.7m } }, probe), p => p.Contains("Matching configuration", StringComparison.Ordinal));
        Assert.Contains(Verify(manifest with { Embedding = manifest.Embedding with { ModelDigest = "sha256:" + new string('0', 64) } }, probe), p => p.Contains("digest", StringComparison.Ordinal));
        Assert.Contains(Verify(manifest with { Metrics = manifest.Metrics with { K = 10 } }, probe), p => p.Contains("Metric definitions", StringComparison.Ordinal));
        Assert.Contains(Verify(manifest with { Data = manifest.Data with { LabelsSha256 = new string('0', 64) } }, probe), p => p.Contains("labels.json", StringComparison.Ordinal));
        Assert.Contains(Verify(manifest with { ExperimentFiles = [.. manifest.ExperimentFiles, new FreezeFileHash("Directory.Packages.props", "x")] }, probe), p => p.Contains("experiment file", StringComparison.Ordinal));
        Assert.Contains(Verify(manifest, probe with { IdentityFailure = EmbeddingFailures.ModelDigestMismatch }), p => p.Contains("identity", StringComparison.Ordinal));

        git.Changed = [FreezeManifest.RelativePath, "src/backend/SkillMatch.Core/Matching/BaselineScorer.cs"];
        Assert.Contains(Verify(manifest, probe), p => p.Contains("exactly", StringComparison.Ordinal));
        git.Changed = [FreezeManifest.RelativePath];

        // Effective-configuration override (user-secrets/environment) of an experiment key is rejected by name only.
        var overridden = EvaluationFreezeVerifier.Configuration(f.Configuration(new Dictionary<string, string?> { ["Ollama:Model"] = "other-model" }));
        Assert.Contains("Ollama:Model", overridden.Overrides);
        Assert.Contains(Verify(manifest, probe with { ConfigurationOverrides = overridden.Overrides, EffectiveConfiguration = overridden.Values }), p => p.Contains("Ollama:Model", StringComparison.Ordinal));
        Assert.Throws<EvaluationSafetyException>(() => EvaluationFreezeVerifier.Authorize(manifest, "sha", probe, ["any problem"], true, EvaluationTestFixture.TestTarget, EvaluationProtocol.KindFormal));

        // A changed label file on disk is detected through the recomputed hash.
        var labelsPath = Path.Combine(f.Root, EvaluationInputs.LabelsPath);
        await File.AppendAllTextAsync(labelsPath, " ", ct);
        var changedProbe = (await EvaluationTestFixture.ProbeAsync(scope.ServiceProvider, git, f)) with { BuildCommit = EvaluationTestFixture.FreezeCommit };
        Assert.Contains(Verify(manifest, changedProbe), p => p.Contains("labels.json", StringComparison.Ordinal));
    }

    [Fact]
    public async Task Formal_run_fails_instead_of_falling_back_when_embeddings_cannot_be_completed()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var f = await EvaluationTestFixture.CreateAsync(database, ct);
        await using var sp = f.Services(database);
        await using var scope = sp.CreateAsyncScope();
        await EvaluationTestFixture.PrepareVectorsAsync(scope.ServiceProvider);
        var (manifest, sha, _, probe) = await f.FreezeAsync(scope.ServiceProvider);
        var auth = EvaluationFreezeVerifier.Authorize(manifest, sha, probe, [], true, EvaluationTestFixture.TestTarget, EvaluationProtocol.KindFormal);
        f.Provider.ProviderWideFailure = EmbeddingFailures.ProviderUnavailable;

        var result = await scope.ServiceProvider.GetRequiredService<EvaluationRunner>()
            .RunAsync(Request(f, EvaluationProtocol.TestSplit, EvaluationProtocol.KindFormal, auth, sha), ct);
        Assert.Equal(EvaluationProtocol.StatusFailed, result.Summary.Status);
        Assert.Contains(result.Summary.Failures, x => x.Contains("instead of falling back", StringComparison.Ordinal));
        Assert.Null(result.Summary.Aggregate);
        Assert.Null(result.RankingsCsv);
        Assert.Null(result.Summary.RankingsSha256);
        Assert.All(result.Summary.Projects.SelectMany(p => p.Strategies), x => Assert.Null(x.Deterministic));

        var folder = EvaluationArtifacts.Publish(f.Root, result);
        Assert.False(File.Exists(Path.Combine(folder, "rankings.csv")));
        var listed = new EvaluationResultsReader(f.Root).List().Single();
        Assert.Equal(EvaluationProtocol.StatusFailed, listed.Status);
        Assert.Null(listed.PrimaryProjects);
    }

    [Fact]
    public async Task Unjudged_eligible_candidate_or_pre_existing_held_out_vector_fails_the_formal_run()
    {
        var ct = TestContext.Current.CancellationToken;
        var removed = EvaluationTestFixture.Id("fx-emp-3");
        await using (var f = await EvaluationTestFixture.CreateAsync(database, ct, keepLabel: r => r.EmployeeId != removed))
        {
            Assert.Contains(f.Inputs().ReviewedLabelProblems(requireCanonicalSize: false), p => p.Contains("missing", StringComparison.Ordinal) || p.Contains("coverage", StringComparison.Ordinal));
            await using var sp = f.Services(database);
            await using var scope = sp.CreateAsyncScope();
            await EvaluationTestFixture.PrepareVectorsAsync(scope.ServiceProvider);
            var git = new FakeWorkingTree(EvaluationTestFixture.ImplementationCommit, EvaluationTestFixture.TrackedFiles);
            var probe = (await EvaluationTestFixture.ProbeAsync(scope.ServiceProvider, git, f)) with { BuildCommit = EvaluationTestFixture.ImplementationCommit };
            Assert.Contains(EvaluationFreezeVerifier.FreezePreconditions(probe, EvaluationTestFixture.ImplementationCommit), p => p.StartsWith("labels:", StringComparison.Ordinal));

            var auth = new FrozenEvaluationAuthorization("sha", "c", "f", f.Inputs().TestProjectIds, TestDatabaseGuard.RequiredDatabase, EvaluationProtocol.KindFormal);
            var result = await scope.ServiceProvider.GetRequiredService<EvaluationRunner>()
                .RunAsync(Request(f, EvaluationProtocol.TestSplit, EvaluationProtocol.KindFormal, auth, "sha"), ct);
            Assert.Equal(EvaluationProtocol.StatusFailed, result.Summary.Status);
            Assert.Contains(result.Summary.Failures, x => x.StartsWith("labels:", StringComparison.Ordinal));
            await using var db = database.CreateAppContext();
            Assert.Equal(0, await db.ProjectEmbeddings.CountAsync(e => f.Inputs().TestProjectIds.Contains(e.ProjectId), ct)); // nothing generated
        }

        await using (var f = await EvaluationTestFixture.CreateAsync(database, ct))
        {
            await using var sp = f.Services(database);
            await using var scope = sp.CreateAsyncScope();
            await EvaluationTestFixture.PrepareVectorsAsync(scope.ServiceProvider);
            var auth = new FrozenEvaluationAuthorization("sha", "c", "f", f.Inputs().TestProjectIds, TestDatabaseGuard.RequiredDatabase, EvaluationProtocol.KindFormal);
            var embeddings = scope.ServiceProvider.GetRequiredService<EmbeddingService>();
            await embeddings.EnsureCurrentAsync(new EmbeddingTargets([], [EvaluationTestFixture.Id("fx-test-1")]), auth, ct);
            var result = await scope.ServiceProvider.GetRequiredService<EvaluationRunner>()
                .RunAsync(Request(f, EvaluationProtocol.TestSplit, EvaluationProtocol.KindFormal, auth, "sha"), ct);
            Assert.Equal(EvaluationProtocol.StatusFailed, result.Summary.Status);
            Assert.Contains(result.Summary.Failures, x => x.Contains("held-out project vectors exist before the run", StringComparison.Ordinal));
        }
    }

    [Fact]
    public async Task Strict_verification_reports_extra_archived_records_and_changed_aliases_without_repairing()
    {
        var ct = TestContext.Current.CancellationToken;
        await using var f = await EvaluationTestFixture.CreateAsync(database, ct);
        await using var db = database.CreateAppContext();
        var verifier = new StrictDatasetVerifier(db);
        Assert.True((await verifier.VerifyAsync(f.Dataset, f.Inputs().TestProjectIds, requireCanonicalSize: false, ct)).Passed);
        Assert.False((await verifier.VerifyAsync(f.Dataset, f.Inputs().TestProjectIds, requireCanonicalSize: true, ct)).Passed);

        var extra = Guid.NewGuid();
        await db.Database.ExecuteSqlAsync($"INSERT INTO employees (id, display_name, title, summary, experience_text, availability, created_at, updated_at, archived_at) VALUES ({extra}, 'Extra', 'Extra', '', '', 'Available', now(), now(), now())", ct);
        await db.Database.ExecuteSqlAsync($"UPDATE skill_aliases SET alias = 'Springy', normalized_alias = 'springy' WHERE alias = 'Spring'", ct);
        var report = await verifier.VerifyAsync(f.Dataset, f.Inputs().TestProjectIds, requireCanonicalSize: false, ct);
        Assert.False(report.Passed);
        Assert.Contains(report.Problems, p => p.Contains(extra.ToString("D"), StringComparison.Ordinal) && p.Contains("extra record", StringComparison.Ordinal));
        Assert.Contains(report.Problems, p => p.StartsWith("alias missing", StringComparison.Ordinal));
        Assert.Contains(report.Problems, p => p.StartsWith("alias not in the canonical taxonomy", StringComparison.Ordinal));
        Assert.Equal(1, await db.Employees.CountAsync(e => e.Id == extra, ct)); // reported, never repaired
    }
}
