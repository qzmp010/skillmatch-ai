namespace SkillMatch.Core.Matching;

/// <summary>One eligible candidate ranked by semantic similarity. <c>Score</c> is S ∈ [0,1].</summary>
public sealed record SemanticResult(Guid EmployeeId, int Rank, double CosineDistance, double CosineSimilarity, double Score, int TieSize);

/// <summary>
/// One eligible candidate ranked by the hybrid score. <c>Score</c> = H = .60·B + .40·S ∈ [0,1]; the two
/// contributions are .60·B and .40·S. Values are decimals derived from the exact comparison value.
/// </summary>
public sealed record HybridResult(
    Guid EmployeeId,
    int Rank,
    decimal Score,
    decimal StructuredContribution,
    decimal SemanticContribution,
    BaselineResult Baseline,
    SemanticResult Semantic,
    int TieSize);

/// <summary>
/// Semantic diagnostic and hybrid ranking (AI_MATCHING_SPEC; frozen w = .60, D17). Pure, no I/O.
/// <list type="bullet">
/// <item>c = 1 − cosineDistance (pgvector <c>&lt;=&gt;</c>), S = clamp((c + 1) / 2, 0, 1). S is not a probability.</item>
/// <item>Semantic order: S descending (exact double comparison), then canonical UUID ascending.</item>
/// <item>Hybrid H = .60·B + .40·S, compared exactly: B is the exact baseline fraction and S is converted
/// losslessly from its double value (<see cref="ExactRational"/>). Equal H ties, then canonical UUID ascending.</item>
/// <item>Both rankings cover the whole eligible pool; an incomplete set of distances is rejected, never ranked partially.</item>
/// </list>
/// <para><b>Numerical limits.</b> Exact comparison applies to the computed scores. The cosine distance is a
/// floating-point value computed by pgvector from float4 vectors, so S is deterministic for identical stored vectors
/// and software, but bit-identical results across hardware or library versions are not guaranteed.</para>
/// </summary>
public static class SemanticHybridScorer
{
    public const decimal StructuredWeight = 0.60m;
    public const decimal SemanticWeight = 0.40m;
    private static readonly ExactRational StructuredFraction = ExactRational.Create(3, 5);
    private static readonly ExactRational SemanticFraction = ExactRational.Create(2, 5);

    /// <summary>Converts a cosine distance to (c, S). Returns false for a non-finite distance.</summary>
    public static bool TryScore(double cosineDistance, out double cosineSimilarity, out double score)
    {
        cosineSimilarity = 1 - cosineDistance;
        score = Math.Clamp((cosineSimilarity + 1) / 2, 0, 1);
        return double.IsFinite(cosineDistance) && double.IsFinite(cosineSimilarity) && double.IsFinite(score);
    }

    public static IReadOnlyList<SemanticResult> RankSemantic(IReadOnlyCollection<Guid> eligibleEmployeeIds, IReadOnlyDictionary<Guid, double> cosineDistances)
    {
        ArgumentNullException.ThrowIfNull(eligibleEmployeeIds);
        ArgumentNullException.ThrowIfNull(cosineDistances);
        var scored = new List<(Guid Id, double Distance, double Similarity, double Score)>(eligibleEmployeeIds.Count);
        foreach (var id in eligibleEmployeeIds.Distinct())
        {
            if (!cosineDistances.TryGetValue(id, out var distance))
            {
                throw new ArgumentException($"No cosine distance for eligible employee {id}; partial semantic rankings are not allowed.", nameof(cosineDistances));
            }

            if (!TryScore(distance, out var similarity, out var score))
            {
                throw new ArgumentException($"Non-finite cosine distance for employee {id}.", nameof(cosineDistances));
            }

            scored.Add((id, distance, similarity, score));
        }

        var ties = scored.GroupBy(s => s.Score).ToDictionary(g => g.Key, g => g.Count());
        return scored
            .OrderByDescending(s => s.Score)
            .ThenBy(s => s.Id, CanonicalUuidOrder.Instance)
            .Select((s, i) => new SemanticResult(s.Id, i + 1, s.Distance, s.Similarity, s.Score, ties[s.Score]))
            .ToList();
    }

    /// <summary>
    /// The exact hybrid comparison value H = 3/5·B + 2/5·S (B exact, S converted losslessly from its double). Ordering and
    /// tie grouping use this value; the SM-06 evaluation runner reuses it to rebuild hybrid tie groups (D86, O4).
    /// </summary>
    public static ExactRational ExactHybrid(BaselineResult baseline, SemanticResult semantic)
    {
        ArgumentNullException.ThrowIfNull(baseline);
        ArgumentNullException.ThrowIfNull(semantic);
        return (StructuredFraction * baseline.ExactScore) + (SemanticFraction * ExactRational.FromDouble(semantic.Score));
    }

    public static IReadOnlyList<HybridResult> RankHybrid(BaselineRanking baseline, IReadOnlyList<SemanticResult> semantic)
    {
        ArgumentNullException.ThrowIfNull(baseline);
        ArgumentNullException.ThrowIfNull(semantic);
        var semanticById = semantic.ToDictionary(s => s.EmployeeId);
        if (semanticById.Count != baseline.Results.Count || baseline.Results.Any(b => !semanticById.ContainsKey(b.EmployeeId)))
        {
            throw new ArgumentException("Semantic results must cover exactly the baseline eligible pool.", nameof(semantic));
        }

        var scored = baseline.Results.Select(b =>
        {
            var s = semanticById[b.EmployeeId];
            var structured = StructuredFraction * b.ExactScore;
            var semanticPart = SemanticFraction * ExactRational.FromDouble(s.Score);
            return (Baseline: b, Semantic: s, Structured: structured, SemanticPart: semanticPart, Hybrid: ExactHybrid(b, s));
        }).ToList();

        var ties = scored.GroupBy(x => x.Hybrid).ToDictionary(g => g.Key, g => g.Count());
        return scored
            .OrderByDescending(x => x.Hybrid)
            .ThenBy(x => x.Baseline.EmployeeId, CanonicalUuidOrder.Instance)
            .Select((x, i) => new HybridResult(
                x.Baseline.EmployeeId, i + 1, x.Hybrid.ToDecimal(), x.Structured.ToDecimal(), x.SemanticPart.ToDecimal(), x.Baseline, x.Semantic, ties[x.Hybrid]))
            .ToList();
    }
}
