using System.Numerics;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using SkillMatch.Core.Domain;
using SkillMatch.Core.Matching;
using SkillMatch.Infrastructure.Matching;
using SkillMatch.Infrastructure.Persistence;

namespace SkillMatch.UnitTests.Matching;

public sealed class CanonicalUuidOrderTests
{
    [Fact]
    public void Orders_by_lowercase_canonical_text()
    {
        // Known fixtures, expected order written by hand from the canonical strings.
        string[] expected =
        [
            "00000000-0000-0000-0000-000000000009",
            "00000000-0000-0000-0000-00000000000a",
            "00000000-0000-0000-0001-000000000000",
            "0000000a-0000-0000-0000-000000000000",
            "9fffffff-ffff-ffff-ffff-ffffffffffff",
            "a0000000-0000-0000-0000-000000000000",
            "ffffffff-ffff-ffff-ffff-fffffffffffe",
        ];
        var shuffled = expected.Reverse().Concat(expected).Distinct().OrderBy(s => s.GetHashCode(StringComparison.Ordinal)).Select(Guid.Parse).ToList();
        Assert.Equal(expected, shuffled.Order(CanonicalUuidOrder.Instance).Select(CanonicalUuidOrder.Canonical));
        Assert.Equal(expected, expected.Reverse().Select(Guid.Parse).Order(CanonicalUuidOrder.Instance).Select(g => g.ToString()));
    }

    [Fact]
    public void Canonical_text_is_lowercase_regardless_of_input_case()
    {
        var id = Guid.Parse("ABCDEF01-2345-6789-ABCD-EF0123456789");
        Assert.Equal("abcdef01-2345-6789-abcd-ef0123456789", CanonicalUuidOrder.Canonical(id));
        Assert.Equal(0, CanonicalUuidOrder.Instance.Compare(id, Guid.Parse("abcdef01-2345-6789-abcd-ef0123456789")));
    }
}

public sealed class ExactDecimalTests
{
    [Theory]
    [InlineData("2.5", 1, 25)]
    [InlineData("5", 2, 500)]
    [InlineData("0", 3, 0)]
    [InlineData("4.44", 2, 444)]
    public void Scaled_integer_is_exact(string value, int scale, long expected) =>
        Assert.Equal(new BigInteger(expected), ExactDecimal.ToScaledInteger(decimal.Parse(value, System.Globalization.CultureInfo.InvariantCulture), scale));

    [Fact]
    public void Fractions_convert_deterministically_without_trailing_zeros()
    {
        Assert.Equal("0.725", ExactDecimal.FromFraction(29, 40).ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal("0.5", ExactDecimal.FromFraction(1, 2).ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal("1", ExactDecimal.FromFraction(7, 7).ToString(System.Globalization.CultureInfo.InvariantCulture));
        Assert.Equal(0.3333333333333333333333333333m, ExactDecimal.FromFraction(1, 3));
        Assert.Equal(ExactDecimal.FromFraction(1, 3), ExactDecimal.FromFraction(200, 600));
        Assert.Equal(100m, ExactDecimal.FromFraction(100, 1));
    }
}

public sealed class MatchExplanationBuilderTests
{
    private static readonly Guid Java = Guid.Parse("00000000-0000-0000-0000-0000000000a1");
    private static readonly Guid Spring = Guid.Parse("00000000-0000-0000-0000-0000000000a2");
    private static readonly Guid Kafka = Guid.Parse("00000000-0000-0000-0000-0000000000a3");
    private static readonly Dictionary<Guid, string> Names = new() { [Java] = "Java", [Spring] = "Spring Boot", [Kafka] = "Apache Kafka" };

    private static (MatchExplanation Explanation, List<Guid> Looked) Explain(MatchProject project, EligibilityCandidate candidate, IReadOnlyList<EligibilityCandidate>? others = null)
    {
        var ranking = BaselineScorer.Rank(project, [candidate, .. others ?? []]);
        var looked = new List<Guid>();
        var result = ranking.Results.Single(r => r.EmployeeId == candidate.EmployeeId);
        return (MatchExplanationBuilder.Build(project, candidate, result, id => { looked.Add(id); return Names[id]; }), looked);
    }

    [Fact]
    public void Explanation_is_grounded_in_recorded_facts_and_computed_components()
    {
        var project = new MatchProject(Guid.NewGuid(), [Java], [Spring, Kafka], null, false);
        var candidate = new EligibilityCandidate(Guid.Parse("00000000-0000-0000-0000-000000000001"), [Java, Spring], 2.5m, Availability.Partial, false);
        var (explanation, looked) = Explain(project, candidate);

        Assert.Equal(
            "Confirmed required skills: Java (1 of 1). Preferred skills matched: Spring Boot (1 of 2); missing: Apache Kafka. " +
            "Experience: 2.5 years recorded against the default target of 5 years, factor 0.50. " +
            "Availability: Partial (not a requirement of this project; not scored). " +
            "Compatibility 72.5 / 100 = required 45.00 + preferred 20.00 + experience 7.50 (rounded for display). " +
            MatchExplanationBuilder.ScoreDisclaimer,
            explanation.Text);
        Assert.All(looked, id => Assert.Contains(id, new[] { Java, Spring, Kafka }));
        Assert.Contains(MatchExplanationBuilder.ConstantRequiredLimitation, explanation.Limitations);
        Assert.Contains(MatchExplanationBuilder.UnusedInputsLimitation, explanation.Limitations);
        Assert.DoesNotContain(explanation.Limitations, l => l.Contains("Tied", StringComparison.Ordinal));
        Assert.DoesNotContain("probability of", explanation.Text.Replace(MatchExplanationBuilder.ScoreDisclaimer, string.Empty, StringComparison.Ordinal), StringComparison.Ordinal);
    }

    [Fact]
    public void Limitations_cover_unknown_years_saturation_ties_and_no_required_skills()
    {
        var unknown = Explain(new MatchProject(Guid.NewGuid(), [], [], null, true),
            new EligibilityCandidate(Guid.NewGuid(), [], null, Availability.Available, false)).Explanation;
        Assert.Contains("Required skills: none listed by the project", unknown.Text, StringComparison.Ordinal);
        Assert.Contains("total years not recorded, factor 0.00", unknown.Text, StringComparison.Ordinal);
        Assert.Contains("Availability: Available (required by this project).", unknown.Text, StringComparison.Ordinal);
        Assert.Contains(MatchExplanationBuilder.UnknownYearsLimitation, unknown.Limitations);
        Assert.Contains(MatchExplanationBuilder.NoRequiredSkillsLimitation, unknown.Limitations);

        var saturatedProject = new MatchProject(Guid.NewGuid(), [Java], [], 3m, false);
        var a = new EligibilityCandidate(Guid.Parse("00000000-0000-0000-0000-000000000001"), [Java], 3m, Availability.Available, false);
        var b = new EligibilityCandidate(Guid.Parse("00000000-0000-0000-0000-000000000002"), [Java], 12m, Availability.Available, false);
        var saturated = Explain(saturatedProject, a, [b]).Explanation;
        Assert.Contains(MatchExplanationBuilder.SaturationLimitation(3m), saturated.Limitations);
        Assert.Contains(MatchExplanationBuilder.TieLimitation(1), saturated.Limitations);
        Assert.Contains("against the project minimum of 3 years, factor 1.00", saturated.Text, StringComparison.Ordinal);
    }
}

public sealed class HeldOutGuardTests
{
    private const string Valid = """
        {"datasetVersion":"synthetic-v1",
         "dev":[{"key":"prj-dev-01","id":"11111111-1111-1111-1111-111111111111"}],
         "test":[{"key":"prj-test-01","id":"22222222-2222-2222-2222-222222222222"},{"key":"prj-test-02","id":"33333333-3333-3333-3333-333333333333"}]}
        """;

    [Fact]
    public void Valid_split_locks_only_test_projects()
    {
        var load = HeldOutSplitPolicy.Parse(Valid);
        Assert.True(load.IsValid);
        Assert.Equal(2, load.LockedProjectIds.Count);
        Assert.Contains(Guid.Parse("22222222-2222-2222-2222-222222222222"), load.LockedProjectIds);
        Assert.DoesNotContain(Guid.Parse("11111111-1111-1111-1111-111111111111"), load.LockedProjectIds);
    }

    [Theory]
    [InlineData("")]
    [InlineData("not json")]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("""{"datasetVersion":"x","dev":[],"test":[]}""")]
    [InlineData("""{"datasetVersion":"x","dev":[],"test":[{"key":"a","id":"00000000-0000-0000-0000-000000000000"}]}""")]
    [InlineData("""{"datasetVersion":"x","dev":[],"test":[{"key":"","id":"22222222-2222-2222-2222-222222222222"}]}""")]
    [InlineData("""{"datasetVersion":"x","dev":[{"key":"d","id":"22222222-2222-2222-2222-222222222222"}],"test":[{"key":"t","id":"22222222-2222-2222-2222-222222222222"}]}""")]
    [InlineData("""{"datasetVersion":"x","dev":[],"test":[{"key":"a","id":"not-a-guid"}]}""")]
    public void Malformed_or_implausible_split_is_invalid(string json)
    {
        var load = HeldOutSplitPolicy.Parse(json);
        Assert.False(load.IsValid);
        Assert.Empty(load.LockedProjectIds);
        Assert.False(string.IsNullOrEmpty(load.Error));
    }

    [Fact]
    public void Relative_path_resolves_from_the_repository_root_not_the_working_directory()
    {
        using var repo = new TempRepo();
        File.WriteAllText(Path.Combine(repo.Root, "SkillMatch.slnx"), "<Solution />");
        Directory.CreateDirectory(Path.Combine(repo.Root, "data", "evaluation", "v1"));
        File.WriteAllText(Path.Combine(repo.Root, "data", "evaluation", "v1", "split.json"), Valid);
        var nested = Directory.CreateDirectory(Path.Combine(repo.Root, "src", "backend", "SkillMatch.Api", "bin")).FullName;

        var load = HeldOutProjectGuard.Load(MatchingOptions.DefaultSplitFile, [nested]);
        Assert.True(load.IsValid, load.Error);
        Assert.Equal(2, load.LockedProjectIds.Count);
    }

    [Fact]
    public void Missing_file_unconfigured_path_or_missing_root_fail_closed()
    {
        using var repo = new TempRepo();
        Assert.False(HeldOutProjectGuard.Load(" ", [repo.Root]).IsValid);
        Assert.False(HeldOutProjectGuard.Load(MatchingOptions.DefaultSplitFile, [repo.Root]).IsValid); // no SkillMatch.slnx above
        File.WriteAllText(Path.Combine(repo.Root, "SkillMatch.slnx"), "<Solution />");
        var missing = HeldOutProjectGuard.Load(MatchingOptions.DefaultSplitFile, [repo.Root]);
        Assert.False(missing.IsValid);
        Assert.Contains("not found", missing.Error, StringComparison.Ordinal);
    }

    [Fact]
    public void Guard_service_blocks_held_out_and_allows_others_and_fails_closed_when_invalid()
    {
        using var repo = new TempRepo();
        var path = Path.Combine(repo.Root, "split.json");
        File.WriteAllText(path, Valid);
        var guard = new HeldOutProjectGuard(Options.Create(new MatchingOptions { SplitFile = path }), new FakeEnvironment(repo.Root), NullLogger<HeldOutProjectGuard>.Instance);
        Assert.Equal(HeldOutDecision.Locked, guard.Check(Guid.Parse("22222222-2222-2222-2222-222222222222")));
        Assert.Equal(HeldOutDecision.Allowed, guard.Check(Guid.Parse("11111111-1111-1111-1111-111111111111")));
        Assert.Equal(HeldOutDecision.Allowed, guard.Check(Guid.NewGuid()));

        File.WriteAllText(path, "{ broken");
        var invalid = new HeldOutProjectGuard(Options.Create(new MatchingOptions { SplitFile = path }), new FakeEnvironment(repo.Root), NullLogger<HeldOutProjectGuard>.Instance);
        Assert.False(invalid.IsValid);
        Assert.Equal(HeldOutDecision.GuardUnavailable, invalid.Check(Guid.NewGuid()));
        Assert.Empty(invalid.LockedProjectIds);
    }

    [Fact]
    public void Repository_split_file_loads_with_ten_locked_test_projects()
    {
        // Reads split.json only (project IDs); never labels or review files.
        var load = HeldOutProjectGuard.Load(MatchingOptions.DefaultSplitFile, [AppContext.BaseDirectory]);
        Assert.True(load.IsValid, load.Error);
        Assert.Equal(10, load.LockedProjectIds.Count);
    }

    private sealed class TempRepo : IDisposable
    {
        public string Root { get; } = Directory.CreateTempSubdirectory("skillmatch-guard-").FullName;

        public void Dispose() => Directory.Delete(Root, recursive: true);
    }

    private sealed class FakeEnvironment(string root) : IHostEnvironment
    {
        public string EnvironmentName { get; set; } = "UnitTest";
        public string ApplicationName { get; set; } = "SkillMatch.UnitTests";
        public string ContentRootPath { get; set; } = root;
        public Microsoft.Extensions.FileProviders.IFileProvider ContentRootFileProvider { get; set; } = new Microsoft.Extensions.FileProviders.NullFileProvider();
    }
}

public sealed class MatchingServiceDependencyTests
{
    [Fact]
    public void Matching_service_has_no_ai_or_http_dependencies()
    {
        var constructor = Assert.Single(typeof(MatchingService).GetConstructors());
        var types = constructor.GetParameters().Select(p => p.ParameterType).ToList();
        Assert.Equal([typeof(SkillMatchDbContext), typeof(HeldOutProjectGuard)], types);
        Assert.DoesNotContain(types, t => t.Namespace?.Contains("Ollama", StringComparison.Ordinal) == true
            || t == typeof(HttpClient) || t.Name.Contains("HttpClientFactory", StringComparison.Ordinal));
    }
}
