using SkillMatch.Core.Domain;
using SkillMatch.Core.Matching;

namespace SkillMatch.UnitTests.Domain;

public sealed class EligibilityRulesTests
{
    private static readonly Guid Java = Guid.Parse("00000000-0000-0000-0000-000000000001");
    private static readonly Guid Spring = Guid.Parse("00000000-0000-0000-0000-000000000002");
    private static readonly Guid JavaScript = Guid.Parse("00000000-0000-0000-0000-000000000003");

    private static EligibilityCandidate Candidate(decimal? years = 5, string availability = Availability.Available, bool archived = false, params Guid[] skills) =>
        new(Guid.NewGuid(), skills, years, availability, archived);

    private static EligibilityRequirements Requirements(decimal? minimumYears = null, bool availabilityRequired = false, params Guid[] required) =>
        new(required, minimumYears, availabilityRequired);

    [Fact]
    public void Eligible_when_all_required_skills_are_confirmed()
    {
        var result = EligibilityRules.Evaluate(Requirements(null, false, Java, Spring), Candidate(5, Availability.Available, false, Java, Spring, JavaScript));
        Assert.True(result.IsEligible);
        Assert.Equal(EligibilityGate.None, result.FailedGates);
    }

    [Fact]
    public void Missing_required_skill_fails_and_JavaScript_does_not_substitute_for_Java()
    {
        var result = EligibilityRules.Evaluate(Requirements(null, false, Java, Spring), Candidate(5, Availability.Available, false, JavaScript, Spring));
        Assert.False(result.IsEligible);
        Assert.Equal(EligibilityGate.MissingRequiredSkill, result.FailedGates);
        Assert.Equal([Java], result.MissingRequiredSkillIds);
    }

    [Theory]
    [InlineData(null)]
    [InlineData(0)]
    public void No_minimum_means_no_experience_gate_even_for_unknown_years(int? minimum)
    {
        var req = Requirements(minimum, false, Java);
        Assert.True(EligibilityRules.Evaluate(req, Candidate(null, Availability.Available, false, Java)).IsEligible);
        Assert.True(EligibilityRules.Evaluate(req, Candidate(0, Availability.Available, false, Java)).IsEligible);
        Assert.True(EligibilityRules.Evaluate(req, Candidate(12, Availability.Available, false, Java)).IsEligible);
    }

    [Fact]
    public void Positive_minimum_requires_known_years_at_or_above_minimum()
    {
        var req = Requirements(4, false, Java);
        Assert.Equal(EligibilityGate.ExperienceUnknown, EligibilityRules.Evaluate(req, Candidate(null, Availability.Available, false, Java)).FailedGates);
        Assert.Equal(EligibilityGate.ExperienceBelowMinimum, EligibilityRules.Evaluate(req, Candidate(3.9m, Availability.Available, false, Java)).FailedGates);
        Assert.True(EligibilityRules.Evaluate(req, Candidate(4, Availability.Available, false, Java)).IsEligible);
        Assert.True(EligibilityRules.Evaluate(req, Candidate(4.5m, Availability.Available, false, Java)).IsEligible);
    }

    [Theory]
    [InlineData(Availability.Available, true)]
    [InlineData(Availability.Partial, false)]
    [InlineData(Availability.Unavailable, false)]
    [InlineData(Availability.Unknown, false)]
    public void Availability_required_admits_only_Available(string availability, bool eligible)
    {
        Assert.Equal(eligible, EligibilityRules.Evaluate(Requirements(null, true, Java), Candidate(5, availability, false, Java)).IsEligible);
        Assert.True(EligibilityRules.Evaluate(Requirements(null, false, Java), Candidate(5, availability, false, Java)).IsEligible);
    }

    [Fact]
    public void Archived_employee_is_never_eligible() =>
        Assert.Equal(EligibilityGate.Archived, EligibilityRules.Evaluate(Requirements(), Candidate(5, Availability.Available, true)).FailedGates);

    [Fact]
    public void Project_without_required_skills_passes_only_the_skill_gate()
    {
        Assert.True(EligibilityRules.Evaluate(Requirements(), Candidate(null, Availability.Unknown)).IsEligible);
        Assert.Equal(EligibilityGate.ExperienceUnknown, EligibilityRules.Evaluate(Requirements(3), Candidate(null)).FailedGates);
        Assert.Equal(EligibilityGate.ExperienceBelowMinimum, EligibilityRules.Evaluate(Requirements(3), Candidate(1)).FailedGates);
        Assert.Equal(EligibilityGate.AvailabilityNotAvailable, EligibilityRules.Evaluate(Requirements(null, true), Candidate(5, Availability.Partial)).FailedGates);
        Assert.Equal(EligibilityGate.Archived, EligibilityRules.Evaluate(Requirements(), Candidate(5, Availability.Available, true)).FailedGates);
    }

    [Fact]
    public void Multiple_failed_gates_are_all_reported()
    {
        var result = EligibilityRules.Evaluate(Requirements(5, true, Java), Candidate(null, Availability.Unavailable, true, Spring));
        Assert.Equal(
            EligibilityGate.MissingRequiredSkill | EligibilityGate.ExperienceUnknown | EligibilityGate.AvailabilityNotAvailable | EligibilityGate.Archived,
            result.FailedGates);
    }

    [Fact]
    public void Version_is_eligibility_v1() => Assert.Equal("eligibility-v1", EligibilityRules.Version);
}
