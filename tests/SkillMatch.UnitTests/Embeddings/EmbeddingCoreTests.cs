using System.Numerics;
using SkillMatch.Core.Domain;
using SkillMatch.Core.Embeddings;
using SkillMatch.Core.Matching;

namespace SkillMatch.UnitTests.Embeddings;

public sealed class CanonicalTextTests
{
    [Fact]
    public void Employee_text_is_tmpl_v1_document_role_with_only_professional_fields()
    {
        var input = CanonicalText.ForEmployee(new EmployeeEmbeddingSource(
            "  Senior   Backend\tEngineer ", "Builds\n\nledgers.", " Ten years of   Java. ", ["Spring Boot", "Java", "Apache Kafka", "Java"]));
        Assert.Equal(EmbeddingTemplate.DocumentRole, input.Role);
        Assert.Equal(
            "title: none | text: Title: Senior Backend Engineer\nSummary: Builds ledgers.\nExperience: Ten years of Java.\nSkills: Apache Kafka, Java, Spring Boot",
            input.Text);
        Assert.Equal(CanonicalText.Sha256Hex(input.Text), input.InputHash);
        Assert.Matches("^[0-9a-f]{64}$", input.InputHash);
    }

    [Fact]
    public void Project_text_is_tmpl_v1_query_role_and_excludes_the_name()
    {
        var input = CanonicalText.ForProject(new ProjectEmbeddingSource("Rebuild the  payments ledger.", ["Java"], []));
        Assert.Equal(EmbeddingTemplate.QueryRole, input.Role);
        Assert.Equal("task: search result | query: Description: Rebuild the payments ledger.\nRequired skills: Java\nPreferred skills: none", input.Text);
    }

    [Fact]
    public void Serialization_is_deterministic_and_sensitive_to_every_included_field()
    {
        EmployeeEmbeddingSource Source(string title = "T", string summary = "S", string exp = "E", string[]? skills = null) => new(title, summary, exp, skills ?? ["A", "B"]);
        var baseHash = CanonicalText.ForEmployee(Source()).InputHash;
        Assert.Equal(baseHash, CanonicalText.ForEmployee(Source(skills: ["B", "A"])).InputHash); // order-independent skills
        Assert.Equal(baseHash, CanonicalText.ForEmployee(Source(summary: "  S \n")).InputHash); // whitespace-normalized
        Assert.NotEqual(baseHash, CanonicalText.ForEmployee(Source(title: "T2")).InputHash);
        Assert.NotEqual(baseHash, CanonicalText.ForEmployee(Source(summary: "S2")).InputHash);
        Assert.NotEqual(baseHash, CanonicalText.ForEmployee(Source(exp: "E2")).InputHash);
        Assert.NotEqual(baseHash, CanonicalText.ForEmployee(Source(skills: ["A", "B renamed"])).InputHash);
    }

    [Fact]
    public void Sha256_matches_the_standard_test_vector() =>
        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", CanonicalText.Sha256Hex("abc"));
}

public sealed class EmbeddingCurrencyTests
{
    private static readonly EmbeddingIdentity Identity = new("embeddinggemma:latest", "sha256:abc123", "tmpl-v1", 3);
    private static readonly CanonicalEmbeddingInput Input = CanonicalText.ForProject(new ProjectEmbeddingSource("d", [], []));

    private static StoredEmbedding Stored(string? hash = null, string model = "embeddinggemma:latest", string digest = "abc123", string template = "tmpl-v1",
        string role = "query", int dims = 3, float[]? vector = null) =>
        new(model, digest, template, role, dims, hash ?? Input.InputHash, vector ?? [1f, 0f, 0f]);

    [Fact]
    public void Matching_metadata_and_valid_vector_is_current() => Assert.True(EmbeddingCurrency.Check(Stored(), Input, Identity).IsUsable);

    [Theory]
    [InlineData("inputHash")]
    [InlineData("model")]
    [InlineData("modelDigest")]
    [InlineData("templateVersion")]
    [InlineData("promptRole")]
    [InlineData("dimensions")]
    public void Any_identity_difference_is_stale(string field)
    {
        var stored = field switch
        {
            "inputHash" => Stored(hash: new string('0', 64)),
            "model" => Stored(model: "other"),
            "modelDigest" => Stored(digest: "sha256:def"),
            "templateVersion" => Stored(template: "tmpl-v2"),
            "promptRole" => Stored(role: "document"),
            _ => Stored(dims: 4),
        };
        var check = EmbeddingCurrency.Check(stored, Input, Identity);
        Assert.Equal(EmbeddingState.Stale, check.State);
        Assert.Equal(field, check.Reason);
    }

    [Theory]
    [InlineData(0f, 0f, 0f, "ZeroNorm")]
    [InlineData(float.NaN, 1f, 0f, "NonFinite")]
    [InlineData(float.PositiveInfinity, 0f, 0f, "NonFinite")]
    public void Invalid_cached_vectors_are_rejected_even_with_matching_metadata(float a, float b, float c, string reason)
    {
        var check = EmbeddingCurrency.Check(Stored(vector: [a, b, c]), Input, Identity);
        Assert.Equal(EmbeddingState.Invalid, check.State);
        Assert.Equal("InvalidVector:" + reason, check.Reason);
    }

    [Fact]
    public void Missing_and_wrong_length_vectors_are_not_usable()
    {
        Assert.Equal(EmbeddingState.Missing, EmbeddingCurrency.Check(null, Input, Identity).State);
        Assert.Equal(EmbeddingState.Invalid, EmbeddingCurrency.Check(Stored(vector: [1f, 0f]), Input, Identity).State);
    }
}

public sealed class SemanticHybridScorerTests
{
    private static readonly Guid Java = Guid.Parse("00000000-0000-0000-0000-0000000000a1");
    private static readonly Guid Spring = Guid.Parse("00000000-0000-0000-0000-0000000000a2");
    private static readonly Guid Kafka = Guid.Parse("00000000-0000-0000-0000-0000000000a3");

    private static Guid Id(int n) => Guid.Parse($"00000000-0000-0000-0000-{n:x12}");

    [Theory]
    [InlineData(0.4, 0.6, 0.8)] // c = .6 → S = .8
    [InlineData(1.0, 0.0, 0.5)]
    [InlineData(0.0, 1.0, 1.0)]
    [InlineData(2.0, -1.0, 0.0)]
    public void Semantic_score_from_cosine_distance(double distance, double expectedC, double expectedS)
    {
        Assert.True(SemanticHybridScorer.TryScore(distance, out var c, out var s));
        Assert.Equal(expectedC, c, 12);
        Assert.Equal(expectedS, s, 12);
    }

    [Theory]
    [InlineData(double.NaN)]
    [InlineData(double.PositiveInfinity)]
    public void Non_finite_distances_are_rejected(double distance) => Assert.False(SemanticHybridScorer.TryScore(distance, out _, out _));

    [Fact]
    public void Clamp_keeps_S_within_bounds() // tiny float excursions beyond [0, 2]
    {
        Assert.True(SemanticHybridScorer.TryScore(-1e-9, out _, out var high));
        Assert.True(SemanticHybridScorer.TryScore(2 + 1e-9, out _, out var low));
        Assert.Equal(1.0, high);
        Assert.Equal(0.0, low);
    }

    [Fact]
    public void Hand_calculated_hybrid_uses_the_fixed_weight_and_reorders_against_baseline()
    {
        // A: B = .725 (P = 1/2, 2.5 y), S = .8 → H = .435 + .32 = .755. B: B = .85, S = .5 → H = .51 + .20 = .71.
        var project = new MatchProject(Guid.NewGuid(), [Java], [Spring, Kafka], null, false);
        var a = new EligibilityCandidate(Id(1), [Java, Spring], 2.5m, Availability.Available, false);
        var b = new EligibilityCandidate(Id(2), [Java, Spring, Kafka], null, Availability.Available, false);
        var baseline = BaselineScorer.Rank(project, [a, b]);
        Assert.Equal([Id(2), Id(1)], baseline.Results.Select(r => r.EmployeeId));

        var semantic = SemanticHybridScorer.RankSemantic([Id(1), Id(2)], new Dictionary<Guid, double> { [Id(1)] = 0.4, [Id(2)] = 1.0 });
        var hybrid = SemanticHybridScorer.RankHybrid(baseline, semantic);
        Assert.Equal([Id(1), Id(2)], hybrid.Select(h => h.EmployeeId));
        Assert.Equal(0.755, (double)hybrid[0].Score, 12);
        Assert.Equal(0.435m, hybrid[0].StructuredContribution);
        Assert.Equal(0.32, (double)hybrid[0].SemanticContribution, 12);
        Assert.Equal(0.71m, hybrid[1].Score);
        Assert.Equal(0.60m, SemanticHybridScorer.StructuredWeight);
    }

    [Fact]
    public void Exact_hybrid_ties_use_uuid_order_and_whole_pool_tie_size()
    {
        // Same B for everyone; S equal for two of them → those two tie exactly.
        var project = new MatchProject(Guid.NewGuid(), [Java], [], null, false);
        int[] order = [3, 1, 2];
        var pool = order.Select(i => new EligibilityCandidate(Id(i), [Java], 5m, Availability.Available, false)).ToList();
        var baseline = BaselineScorer.Rank(project, pool);
        var semantic = SemanticHybridScorer.RankSemantic(pool.Select(p => p.EmployeeId).ToList(),
            new Dictionary<Guid, double> { [Id(1)] = 0.5, [Id(2)] = 0.25, [Id(3)] = 0.25 });
        var hybrid = SemanticHybridScorer.RankHybrid(baseline, semantic);
        Assert.Equal([Id(2), Id(3), Id(1)], hybrid.Select(h => h.EmployeeId));
        Assert.Equal([2, 2, 1], hybrid.Select(h => h.TieSize));
        Assert.Equal([Id(2), Id(3), Id(1)], semantic.Select(s => s.EmployeeId));
    }

    [Fact]
    public void Partial_semantic_coverage_is_rejected_never_ranked()
    {
        var project = new MatchProject(Guid.NewGuid(), [Java], [], null, false);
        int[] ids = [1, 2];
        var pool = ids.Select(i => new EligibilityCandidate(Id(i), [Java], 5m, Availability.Available, false)).ToList();
        Assert.Throws<ArgumentException>(() => SemanticHybridScorer.RankSemantic([Id(1), Id(2)], new Dictionary<Guid, double> { [Id(1)] = 0.3 }));
        var baseline = BaselineScorer.Rank(project, pool);
        var oneOnly = SemanticHybridScorer.RankSemantic([Id(1)], new Dictionary<Guid, double> { [Id(1)] = 0.3 });
        Assert.Throws<ArgumentException>(() => SemanticHybridScorer.RankHybrid(baseline, oneOnly));
    }
}

public sealed class ExactRationalTests
{
    [Fact]
    public void Doubles_convert_exactly()
    {
        var tenth = ExactRational.FromDouble(0.1);
        Assert.Equal(new BigInteger(3602879701896397), tenth.Numerator);
        Assert.Equal(BigInteger.One << 55, tenth.Denominator);
        Assert.Equal(ExactRational.Create(1, 2), ExactRational.FromDouble(0.5));
        Assert.Equal(ExactRational.Create(0, 1), ExactRational.FromDouble(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => ExactRational.FromDouble(double.NaN));
    }

    [Fact]
    public void Arithmetic_and_comparison_are_exact()
    {
        var a = ExactRational.Create(3, 5) * ExactRational.Create(29, 40) + ExactRational.Create(2, 5) * ExactRational.FromDouble(0.5);
        Assert.Equal(ExactRational.Create(1270, 2000), a); // .435 + .2 = .635
        Assert.True(ExactRational.Create(1, 3) < ExactRational.Create(334, 1000));
        Assert.Equal(0.635m, a.ToDecimal());
    }
}
