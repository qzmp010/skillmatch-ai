using SkillMatch.Core.Evaluation;
using SkillMatch.Infrastructure.Evaluation;

namespace SkillMatch.UnitTests.Evaluation;

public sealed class EvaluationGuardAndManifestTests
{
    private const string Dev = "Host=127.0.0.1;Port=5433;Database=skillmatch;Username=u;Password=placeholder-not-a-secret";

    [Fact]
    public void Evaluation_connection_is_derived_and_verified_exactly()
    {
        var derived = EvaluationDatabaseGuard.DeriveConnectionString(Dev, EvaluationDatabaseTarget.Production);
        Assert.Contains("Database=skillmatch_eval", derived, StringComparison.Ordinal);
        Assert.Throws<EvaluationSafetyException>(() => EvaluationDatabaseGuard.DeriveConnectionString(null, EvaluationDatabaseTarget.Production));
        Assert.Throws<EvaluationSafetyException>(() => EvaluationDatabaseGuard.Verify("Host=db.example.com;Port=5433;Database=skillmatch_eval", EvaluationDatabaseTarget.Production));
        Assert.Throws<EvaluationSafetyException>(() => EvaluationDatabaseGuard.Verify("Host=127.0.0.1;Port=5432;Database=skillmatch_eval", EvaluationDatabaseTarget.Production));
        Assert.Throws<EvaluationSafetyException>(() => EvaluationDatabaseGuard.Verify("Host=127.0.0.1;Port=5433;Database=skillmatch", EvaluationDatabaseTarget.Production));
        Assert.Throws<EvaluationSafetyException>(() => EvaluationDatabaseGuard.Verify("Host=127.0.0.1;Port=5433;Database=SKILLMATCH_EVAL", EvaluationDatabaseTarget.Production));
        EvaluationDatabaseGuard.Verify("Host=localhost;Port=5433;Database=skillmatch_eval", EvaluationDatabaseTarget.Production);
    }

    [Fact]
    public void Ordinary_use_of_the_evaluation_database_is_rejected()
    {
        EvaluationDatabaseGuard.RejectForOrdinaryUse(Dev);
        EvaluationDatabaseGuard.RejectForOrdinaryUse(null);
        Assert.Throws<EvaluationSafetyException>(() => EvaluationDatabaseGuard.RejectForOrdinaryUse("Host=127.0.0.1;Port=5433;Database=skillmatch_eval"));
    }

    [Fact]
    public void Canonical_size_and_test_database_seams_are_not_part_of_any_public_api()
    {
        // The only public evaluation target is Production; the skillmatch_test seam needs the internal constructor.
        Assert.Empty(typeof(EvaluationDatabaseTarget).GetConstructors());
        Assert.Empty(typeof(FrozenEvaluationAuthorization).GetConstructors());
        var publicMethods = new[] { typeof(SkillMatch.Core.Dataset.DatasetValidator).Assembly, typeof(EvaluationDatabaseGuard).Assembly }
            .SelectMany(a => a.GetExportedTypes())
            .SelectMany(t => t.GetMethods(System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static))
            .Where(m => m.GetParameters().Any(p => p.Name == "requireCanonicalSize"))
            .Select(m => $"{m.DeclaringType!.Name}.{m.Name}")
            .ToList();
        Assert.Empty(publicMethods);
    }

    [Fact]
    public void Results_root_must_be_an_existing_absolute_directory()
    {
        Assert.Throws<ArgumentException>(() => new EvaluationResultsReader("relative/path"));
        Assert.Throws<ArgumentException>(() => new EvaluationResultsReader(Path.Combine(Path.GetTempPath(), "skillmatch-missing-" + Guid.NewGuid().ToString("N"))));
        _ = new EvaluationResultsReader(Path.GetTempPath()).List(); // an existing absolute directory is accepted
    }

    [Fact]
    public void Run_ids_follow_the_strict_pattern()
    {
        var id = EvaluationProtocol.NewRunId(new DateTimeOffset(2026, 12, 10, 1, 2, 3, TimeSpan.Zero), "test", "formal", new string('a', 40));
        Assert.Equal("20261210T010203Z-test-formal-aaaaaaaaaaaa", id);
        Assert.Matches(EvaluationProtocol.RunIdPattern(), id);
        Assert.DoesNotMatch(EvaluationProtocol.RunIdPattern(), "../20261210T010203Z-test-formal-aaaaaaaaaaaa");
        Assert.DoesNotMatch(EvaluationProtocol.RunIdPattern(), "20261210T010203Z-test-formal-aaaaaaaaaaaa/..");
    }

    [Fact]
    public void Experiment_paths_cover_build_backend_data_and_docker_but_not_the_manifest()
    {
        Assert.True(EvaluationFreezeVerifier.IsExperimentPath("src/backend/SkillMatch.Core/Matching/BaselineScorer.cs"));
        Assert.True(EvaluationFreezeVerifier.IsExperimentPath("src/backend/SkillMatch.Infrastructure/Persistence/Migrations/x.cs"));
        Assert.True(EvaluationFreezeVerifier.IsExperimentPath("src/backend/SkillMatch.Api/appsettings.json"));
        Assert.True(EvaluationFreezeVerifier.IsExperimentPath("Directory.Packages.props"));
        Assert.True(EvaluationFreezeVerifier.IsExperimentPath("compose.yaml"));
        Assert.True(EvaluationFreezeVerifier.IsExperimentPath("docker/db/init/02-create-eval-db.sql"));
        Assert.True(EvaluationFreezeVerifier.IsExperimentPath("data/evaluation/v1/labels.json"));
        Assert.False(EvaluationFreezeVerifier.IsExperimentPath(FreezeManifest.RelativePath));
        Assert.False(EvaluationFreezeVerifier.IsExperimentPath("src/frontend/src/App.tsx"));
    }

    [Fact]
    public void Vector_fingerprints_are_deterministic_and_order_independent_for_sets()
    {
        float[] a = [1f, 0f, 0.5f];
        float[] b = [1f, 0f, 0.5000001f];
        Assert.Equal(EvaluationVectors.Fingerprint(a), EvaluationVectors.Fingerprint([1f, 0f, 0.5f]));
        Assert.NotEqual(EvaluationVectors.Fingerprint(a), EvaluationVectors.Fingerprint(b));
        var x = new StoredVectorInfo("employee", Guid.Parse("00000000-0000-0000-0000-000000000001"), "m", "d", "t", "document", 3, "h1", true, "f1");
        var y = x with { EntityId = Guid.Parse("00000000-0000-0000-0000-000000000002"), Fingerprint = "f2" };
        Assert.Equal(EvaluationVectors.SetSha256([x, y]), EvaluationVectors.SetSha256([y, x]));
        Assert.NotEqual(EvaluationVectors.SetSha256([x, y]), EvaluationVectors.SetSha256([x, y with { Fingerprint = "f3" }]));
    }

    [Fact]
    public void Expected_protocol_constants_are_the_approved_values()
    {
        var m = EvaluationFreezeVerifier.ExpectedMatching();
        Assert.Equal(("eligibility-v1", "scoring-v1"), (m.EligibilityVersion, m.ScoringVersion));
        Assert.Equal((0.45m, 0.40m, 0.15m, 0.60m, 0.40m), (m.RequiredWeight, m.PreferredWeight, m.ExperienceWeight, m.StructuredWeight, m.SemanticWeight));
        var metrics = EvaluationFreezeVerifier.ExpectedMetrics();
        Assert.Equal(("metrics-v1", 5, 2, 5), (metrics.Version, metrics.K, metrics.RelevantGrade, metrics.WarmRepetitions));
    }
}
