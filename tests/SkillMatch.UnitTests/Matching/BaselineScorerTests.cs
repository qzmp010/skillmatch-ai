using SkillMatch.Core.Domain;
using SkillMatch.Core.Matching;

namespace SkillMatch.UnitTests.Matching;

/// <summary>
/// Hand-calculated <c>scoring-v1</c> fixtures (independent test data; no dataset or label files).
/// B = .45R + .40P + .15E; target = minimumYears when &gt; 0, else 5.
/// </summary>
public sealed class BaselineScorerTests
{
    private static readonly Guid Project = Guid.Parse("99999999-0000-0000-0000-000000000000");
    private static readonly Guid Java = Guid.Parse("00000000-0000-0000-0000-0000000000a1");
    private static readonly Guid Spring = Guid.Parse("00000000-0000-0000-0000-0000000000a2");
    private static readonly Guid Kafka = Guid.Parse("00000000-0000-0000-0000-0000000000a3");
    private static readonly Guid Docker = Guid.Parse("00000000-0000-0000-0000-0000000000a4");
    private static readonly Guid JavaScript = Guid.Parse("00000000-0000-0000-0000-0000000000a5");
    private static readonly Guid Kotlin = Guid.Parse("00000000-0000-0000-0000-0000000000a6");

    private static Guid Id(int n) => Guid.Parse($"00000000-0000-0000-0000-{n:x12}");

    private static EligibilityCandidate C(int id, decimal? years, string availability = Availability.Available, params Guid[] skills) =>
        new(Id(id), skills, years, availability, Archived: false);

    private static MatchProject P(Guid[] required, Guid[] preferred, decimal? minimumYears = null, bool availabilityRequired = false) =>
        new(Project, required, preferred, minimumYears, availabilityRequired);

    private static BaselineResult Single(MatchProject project, EligibilityCandidate candidate) =>
        Assert.Single(BaselineScorer.Rank(project, [candidate]).Results);

    [Fact]
    public void Hand_calculated_half_preferred_half_experience()
    {
        // R = 1, P = 1/2, E = 2.5/5 = .5 → B = .45 + .20 + .075 = .725
        var r = Single(P([Java], [Spring, Kafka]), C(1, 2.5m, Availability.Available, Java, Spring));
        Assert.Equal(0.725m, r.Score);
        Assert.Equal(1m, r.Components.Required);
        Assert.Equal(0.5m, r.Components.Preferred);
        Assert.Equal(0.5m, r.Components.Experience);
        Assert.Equal(5m, r.Components.TargetYears);
        Assert.Equal(0.45m, r.Components.RequiredContribution);
        Assert.Equal(0.2m, r.Components.PreferredContribution);
        Assert.Equal(0.075m, r.Components.ExperienceContribution);
        Assert.Equal([Java], r.MatchedRequiredSkillIds);
        Assert.Equal([Spring], r.MatchedPreferredSkillIds);
        Assert.Equal([Kafka], r.MissingPreferredSkillIds);
    }

    [Theory]
    [InlineData(null, 0.85)] // unknown years, no minimum: passes the gate, E = 0 → .45 + .40
    [InlineData(0.0, 0.85)] // zero years: E = 0
    [InlineData(7.0, 1.0)] // 7/5 capped at 1
    [InlineData(5.0, 1.0)]
    [InlineData(1.2, 0.886)] // E = .24 → .036
    public void Experience_factor_with_default_target(double? years, double expected)
    {
        var r = Single(P([Java], [Spring, Kafka]), C(1, (decimal?)years, Availability.Available, Java, Spring, Kafka));
        Assert.Equal((decimal)expected, r.Score);
        Assert.InRange(r.Components.Experience, 0m, 1m);
    }

    [Fact]
    public void Minimum_years_zero_behaves_like_null()
    {
        var withNull = Single(P([Java], [], null), C(1, null, Availability.Available, Java));
        var withZero = Single(P([Java], [], 0m), C(1, null, Availability.Available, Java));
        Assert.Equal(withNull.Score, withZero.Score);
        Assert.Equal(5m, withZero.Components.TargetYears);
        Assert.Equal(0.85m, withZero.Score); // R = 1, P = 1 (no preferred), E = 0
    }

    [Fact]
    public void Positive_minimum_is_the_target_and_experience_saturates()
    {
        var project = P([Java], [Spring, Kafka], minimumYears: 3m);
        var ranking = BaselineScorer.Rank(project,
        [
            C(1, 3m, Availability.Available, Java),
            C(2, 10m, Availability.Available, Java),
            C(3, 2.9m, Availability.Available, Java),
            C(4, null, Availability.Available, Java),
        ]);

        Assert.Equal(3m, ranking.TargetYears);
        Assert.Equal(2, ranking.EligibleCount);
        Assert.All(ranking.Results, r => Assert.Equal(1m, r.Components.Experience));
        Assert.All(ranking.Results, r => Assert.Equal(0.60m, r.Score)); // .45 + 0 + .15: 10 years earns nothing over 3
        Assert.Equal(2, ranking.Results[0].TieSize);
        Assert.Equal(1, ranking.ExcludedByGate.ExperienceBelowMinimum);
        Assert.Equal(1, ranking.ExcludedByGate.ExperienceUnknown);
    }

    [Fact]
    public void Empty_required_and_preferred_sets_give_terms_of_one()
    {
        var r = Single(P([], []), C(1, 2.5m, Availability.Unavailable));
        Assert.Equal(1m, r.Components.Required);
        Assert.Equal(1m, r.Components.Preferred);
        Assert.Equal(0.925m, r.Score); // .45 + .40 + .15 × .5
    }

    [Fact]
    public void Availability_gate_applies_only_when_required()
    {
        EligibilityCandidate[] pool =
        [
            C(1, 5m, Availability.Available, Java),
            C(2, 5m, Availability.Partial, Java),
            C(3, 5m, Availability.Unknown, Java),
            C(4, 5m, Availability.Unavailable, Java),
        ];
        var required = BaselineScorer.Rank(P([Java], [], availabilityRequired: true), pool);
        Assert.Equal([Id(1)], required.Results.Select(r => r.EmployeeId));
        Assert.Equal(3, required.ExcludedByGate.AvailabilityNotAvailable);

        var notRequired = BaselineScorer.Rank(P([Java], [], availabilityRequired: false), pool);
        Assert.Equal(4, notRequired.EligibleCount);
    }

    [Fact]
    public void Required_skills_match_by_canonical_id_only()
    {
        // JavaScript and Kotlin are distinct skills: neither substitutes for Java.
        var ranking = BaselineScorer.Rank(P([Java], [Spring]),
        [
            C(1, 5m, Availability.Available, JavaScript, Spring),
            C(2, 5m, Availability.Available, Kotlin, Spring),
            C(3, 5m, Availability.Available, Java),
        ]);
        Assert.Equal([Id(3)], ranking.Results.Select(r => r.EmployeeId));
        Assert.Equal(2, ranking.ExcludedByGate.MissingRequiredSkill);
        Assert.Empty(ranking.Results[0].MatchedPreferredSkillIds);
    }

    [Fact]
    public void Eligibility_is_exactly_eligibility_v1()
    {
        var random = new Random(20261209);
        Guid[] skills = [Java, Spring, Kafka, Docker, JavaScript, Kotlin];
        for (var trial = 0; trial < 50; trial++)
        {
            var requirements = new EligibilityRequirements(
                skills.Where(_ => random.Next(4) == 0).ToList(), random.Next(3) == 0 ? random.Next(0, 6) : null, random.Next(2) == 0);
            var project = new MatchProject(Project, requirements.RequiredSkillIds, [Docker], requirements.MinimumYears, requirements.AvailabilityRequired);
            var pool = Enumerable.Range(1, 30).Select(i => C(i, random.Next(5) == 0 ? null : random.Next(0, 100) / 10m,
                Availability.All[random.Next(Availability.All.Count)], skills.Where(_ => random.Next(2) == 0).ToArray())).ToList();

            var ranking = BaselineScorer.Rank(project, pool);
            var expectedEligible = pool.Where(c => EligibilityRules.Evaluate(requirements, c).IsEligible).Select(c => c.EmployeeId).ToHashSet();
            Assert.Equal(expectedEligible, ranking.Results.Select(r => r.EmployeeId).ToHashSet());
            Assert.Equal(pool.Count - expectedEligible.Count, ranking.ExcludedCount);
        }
    }

    [Fact]
    public void Excluded_count_is_unique_while_gate_counts_can_overlap()
    {
        // Employee 1 fails three gates at once; employee 2 fails one.
        var ranking = BaselineScorer.Rank(P([Java], [], minimumYears: 4m, availabilityRequired: true),
        [
            C(1, null, Availability.Partial),
            C(2, 6m, Availability.Available),
            C(3, 6m, Availability.Available, Java),
        ]);
        Assert.Equal(2, ranking.ExcludedCount);
        Assert.Equal(2, ranking.ExcludedByGate.MissingRequiredSkill);
        Assert.Equal(1, ranking.ExcludedByGate.ExperienceUnknown);
        Assert.Equal(1, ranking.ExcludedByGate.AvailabilityNotAvailable);
    }

    [Fact]
    public void Archived_employees_are_outside_the_pool()
    {
        var ranking = BaselineScorer.Rank(P([Java], []),
        [
            C(1, 5m, Availability.Available, Java),
            new EligibilityCandidate(Id(2), [Java], 5m, Availability.Available, Archived: true),
        ]);
        Assert.Equal(1, ranking.CandidateCount);
        Assert.Equal(1, ranking.EligibleCount);
        Assert.Equal(0, ranking.ExcludedCount);
    }

    [Fact]
    public void No_eligible_candidates_returns_an_empty_ranking()
    {
        var ranking = BaselineScorer.Rank(P([Java], [], minimumYears: 8m), [C(1, 6m, Availability.Available, Java), C(2, 9m, Availability.Available)]);
        Assert.Empty(ranking.Results);
        Assert.Equal(0, ranking.EligibleCount);
        Assert.Equal(2, ranking.ExcludedCount);
    }

    [Fact]
    public void Mathematically_equal_scores_from_different_components_tie_and_use_uuid_order()
    {
        // |preferred| = 8, target 5. A: P = 3/8, E = 0 → .45 + .15 = .60. B: P = 0, E = 1 → .45 + .15 = .60.
        Guid[] preferred = Enumerable.Range(0, 8).Select(i => Guid.Parse($"00000000-0000-0000-0001-{i:x12}")).ToArray();
        var a = new EligibilityCandidate(Guid.Parse("bbbbbbbb-0000-0000-0000-000000000000"), [Java, .. preferred[..3]], null, Availability.Available, false);
        var b = new EligibilityCandidate(Guid.Parse("aaaaaaaa-0000-0000-0000-000000000000"), [Java], 5m, Availability.Available, false);
        var ranking = BaselineScorer.Rank(P([Java], preferred), [a, b]);
        Assert.Equal(ranking.Results[0].Score, ranking.Results[1].Score);
        Assert.Equal(0.6m, ranking.Results[0].Score);
        Assert.All(ranking.Results, r => Assert.Equal(2, r.TieSize));
        Assert.Equal([b.EmployeeId, a.EmployeeId], ranking.Results.Select(r => r.EmployeeId));
    }

    [Fact]
    public void Repeating_fraction_scores_are_exact_and_equal_inputs_tie()
    {
        // |preferred| = 3: P = 1/3 has no finite decimal form. Equal inputs must give identical values and one tie group.
        Guid[] preferred = [Spring, Kafka, Docker];
        var ranking = BaselineScorer.Rank(P([Java], preferred),
        [
            C(2, null, Availability.Available, Java, Kafka),
            C(1, null, Availability.Available, Java, Spring),
            C(3, null, Availability.Available, Java, Docker),
        ]);
        Assert.All(ranking.Results, r => Assert.Equal(3, r.TieSize));
        Assert.Single(ranking.Results.Select(r => r.Score).Distinct());
        Assert.Equal(0.5833333333333333333333333333m, ranking.Results[0].Score); // .45 + .4/3, truncated after 28 digits
        Assert.Equal([Id(1), Id(2), Id(3)], ranking.Results.Select(r => r.EmployeeId));
    }

    [Fact]
    public void Different_scores_that_display_identically_keep_their_unrounded_order()
    {
        // X: P = 2/3, E = 0 → .716666…  Y: P = 1/3, E = 4.44/5 = .888 → .45 + .133333… + .1332 = .716533…
        // Both display as 71.7, and Y has the smaller UUID, but X must rank first.
        Guid[] preferred = [Spring, Kafka, Docker];
        var x = C(9, null, Availability.Available, Java, Spring, Kafka);
        var y = C(1, 4.44m, Availability.Available, Java, Spring);
        var ranking = BaselineScorer.Rank(P([Java], preferred), [y, x]);
        Assert.Equal([x.EmployeeId, y.EmployeeId], ranking.Results.Select(r => r.EmployeeId));
        Assert.Equal(Math.Round(ranking.Results[0].Score * 100, 1), Math.Round(ranking.Results[1].Score * 100, 1));
        Assert.True(ranking.Results[0].Score > ranking.Results[1].Score);
        Assert.All(ranking.Results, r => Assert.Equal(1, r.TieSize));
    }

    [Fact]
    public void Tie_size_counts_the_whole_eligible_pool()
    {
        var pool = Enumerable.Range(1, 12).Select(i => C(i, 5m, Availability.Available, Java)).ToList();
        var ranking = BaselineScorer.Rank(P([Java], [Spring]), pool);
        Assert.All(ranking.Results, r => Assert.Equal(12, r.TieSize));
        Assert.Equal(Enumerable.Range(1, 12).Select(Id), ranking.Results.Select(r => r.EmployeeId));
    }

    [Fact]
    public void Ties_follow_canonical_uuid_order_for_every_input_permutation()
    {
        Guid[] ids =
        [
            Guid.Parse("ffffffff-0000-0000-0000-000000000000"),
            Guid.Parse("00000000-0000-0000-0000-00000000000b"),
            Guid.Parse("10000000-0000-0000-0000-000000000000"),
            Guid.Parse("00000000-0000-0000-0000-00000000000a"),
        ];
        Guid[] expected =
        [
            Guid.Parse("00000000-0000-0000-0000-00000000000a"),
            Guid.Parse("00000000-0000-0000-0000-00000000000b"),
            Guid.Parse("10000000-0000-0000-0000-000000000000"),
            Guid.Parse("ffffffff-0000-0000-0000-000000000000"),
        ];
        foreach (var permutation in Permutations(ids))
        {
            var pool = permutation.Select(id => new EligibilityCandidate(id, [Java], 4m, Availability.Available, false)).ToList();
            var ranking = BaselineScorer.Rank(P([Java], []), pool);
            Assert.Equal(expected, ranking.Results.Select(r => r.EmployeeId));
            Assert.Equal([1, 2, 3, 4], ranking.Results.Select(r => r.Rank));
        }
    }

    [Fact]
    public void Identical_inputs_give_identical_results_and_order_is_input_independent()
    {
        var random = new Random(7);
        var pool = Enumerable.Range(1, 40).Select(i => C(i, random.Next(4) == 0 ? null : random.Next(0, 120) / 10m,
            Availability.Available, [Java, .. new[] { Spring, Kafka, Docker }.Where(_ => random.Next(2) == 0)])).ToList();
        var project = P([Java], [Spring, Kafka, Docker]);
        var first = BaselineScorer.Rank(project, pool);
        var again = BaselineScorer.Rank(project, pool);
        var reversed = BaselineScorer.Rank(project, pool.AsEnumerable().Reverse().ToList());
        Assert.Equal(Describe(first), Describe(again));
        Assert.Equal(Describe(first), Describe(reversed));
    }

    [Fact]
    public void Score_components_stay_within_bounds_and_order_is_consistent()
    {
        var random = new Random(20261210);
        Guid[] skills = [Java, Spring, Kafka, Docker, JavaScript, Kotlin];
        for (var trial = 0; trial < 40; trial++)
        {
            var shuffled = skills.OrderBy(_ => random.Next()).ToArray();
            var nRequired = random.Next(0, 3);
            var nPreferred = random.Next(0, 4);
            var project = P(shuffled[..nRequired], shuffled[nRequired..(nRequired + nPreferred)], random.Next(3) == 0 ? random.Next(1, 8) : null);
            var pool = Enumerable.Range(1, 25).Select(i => C(i, random.Next(5) == 0 ? null : random.Next(0, 250) / 10m,
                Availability.Available, skills.Where(_ => random.Next(3) > 0).ToArray())).ToList();
            var ranking = BaselineScorer.Rank(project, pool);
            for (var i = 0; i < ranking.Results.Count; i++)
            {
                var r = ranking.Results[i];
                Assert.InRange(r.Components.Required, 0m, 1m);
                Assert.InRange(r.Components.Preferred, 0m, 1m);
                Assert.InRange(r.Components.Experience, 0m, 1m);
                Assert.InRange(r.Score, 0.45m, 1m);
                var sum = r.Components.RequiredContribution + r.Components.PreferredContribution + r.Components.ExperienceContribution;
                Assert.InRange(Math.Abs(sum - r.Score), 0m, 1e-26m);
                Assert.Equal(i + 1, r.Rank);
                if (i > 0)
                {
                    var previous = ranking.Results[i - 1];
                    Assert.True(previous.Score >= r.Score);
                    if (previous.Score == r.Score)
                    {
                        Assert.True(CanonicalUuidOrder.Instance.Compare(previous.EmployeeId, r.EmployeeId) < 0);
                    }
                }
            }
        }
    }

    [Fact]
    public void Duplicate_candidates_are_rejected()
    {
        Assert.Throws<ArgumentException>(() => BaselineScorer.Rank(P([Java], []), [C(1, 1m), C(1, 2m)]));
    }

    private static string Describe(BaselineRanking ranking) =>
        string.Join("|", ranking.Results.Select(r => $"{r.Rank}:{r.EmployeeId}:{r.Score}:{r.TieSize}"));

    private static IEnumerable<Guid[]> Permutations(Guid[] items)
    {
        if (items.Length <= 1)
        {
            yield return items;
            yield break;
        }

        for (var i = 0; i < items.Length; i++)
        {
            var rest = items.Where((_, j) => j != i).ToArray();
            foreach (var tail in Permutations(rest))
            {
                yield return [items[i], .. tail];
            }
        }
    }
}
