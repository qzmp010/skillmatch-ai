using System.Globalization;
using System.Text;

namespace SkillMatch.Core.Matching;

/// <summary>Deterministic explanation of one baseline result: a short text plus the limitations that apply.</summary>
public sealed record MatchExplanation(string Text, IReadOnlyList<string> Limitations);

/// <summary>
/// Builds explanations only from recorded facts (confirmed skills, total years, availability, project settings)
/// and the computed <c>scoring-v1</c> components. It never infers skills, proficiency or suitability, and it never
/// presents the score as a probability. Numbers in text are rounded for display only; ranking uses unrounded values.
/// </summary>
public static class MatchExplanationBuilder
{
    public const string ScoreDisclaimer = "This is a relative compatibility score for ranking, not a probability of success.";
    public const string ConstantRequiredLimitation =
        "Every eligible candidate holds all required skills, so the required-skill term (45 points) is the same for all of them. Only preferred-skill coverage and experience change the order.";
    public static string SaturationLimitation(decimal minimumYears) =>
        $"The project enforces a minimum of {Years(minimumYears)} years, which is also the experience target. Every eligible candidate meets it, so the experience factor is 1 for all of them and experience beyond the minimum earns nothing.";
    public const string UnknownYearsLimitation = "Total years of experience are not recorded for this employee, so the experience factor is 0.";
    public static string TieLimitation(int others) =>
        Invariant($"Tied with {others} other eligible candidate(s) on exactly the same score. Their order is by employee ID only and carries no meaning.");
    public const string NoRequiredSkillsLimitation = "The project lists no required skills, so the skill gate admits every active employee who passes the other gates.";
    public const string UnusedInputsLimitation =
        "scoring-v1 uses confirmed skills and total years only. Skill proficiency, per-skill years, certifications and free-text profile descriptions are not scored.";

    public const string SemanticLimitation =
        "Semantic similarity compares the project text with the profile text. It does not prove a skill or qualification; required skills are enforced only by the structured eligibility gate.";
    public const string EffectiveWeightsLimitation =
        "Because the required-skill term is the same for every eligible candidate, the hybrid score's variable weights are effectively .24 preferred skills, .09 experience and .40 semantic similarity.";

    /// <summary>Deterministic sentence describing the semantic and (optionally) hybrid computation for one candidate.</summary>
    public static string SemanticSentence(SemanticResult semantic, HybridResult? hybrid)
    {
        ArgumentNullException.ThrowIfNull(semantic);
        var text = Invariant($"Semantic similarity S = {semantic.Score:0.000} (cosine similarity {semantic.CosineSimilarity:0.000}) between the project text and the profile text.");
        if (hybrid is not null)
        {
            text += Invariant($" Hybrid {hybrid.Score * 100:0.0} / 100 = 0.60 × structured {hybrid.Baseline.Score * 100:0.00} + 0.40 × semantic {semantic.Score * 100:0.00} (rounded for display).");
        }

        return text + " Similarity does not prove a skill.";
    }

    public static MatchExplanation Build(
        MatchProject project,
        EligibilityCandidate candidate,
        BaselineResult result,
        Func<Guid, string> skillName)
    {
        ArgumentNullException.ThrowIfNull(project);
        ArgumentNullException.ThrowIfNull(candidate);
        ArgumentNullException.ThrowIfNull(result);
        ArgumentNullException.ThrowIfNull(skillName);
        var c = result.Components;
        var text = new StringBuilder();

        var requiredCount = project.RequiredSkillIds.Distinct().Count();
        if (requiredCount == 0)
        {
            text.Append("Required skills: none listed by the project (required term 1). ");
        }
        else
        {
            text.Append(Invariant($"Confirmed required skills: {Names(result.MatchedRequiredSkillIds, skillName)} ({result.MatchedRequiredSkillIds.Count} of {requiredCount}). "));
        }

        var preferredCount = result.MatchedPreferredSkillIds.Count + result.MissingPreferredSkillIds.Count;
        if (preferredCount == 0)
        {
            text.Append("Preferred skills: none listed by the project (preferred term 1). ");
        }
        else
        {
            text.Append(Invariant($"Preferred skills matched: {(result.MatchedPreferredSkillIds.Count == 0 ? "none" : Names(result.MatchedPreferredSkillIds, skillName))} ({result.MatchedPreferredSkillIds.Count} of {preferredCount})"));
            text.Append(result.MissingPreferredSkillIds.Count == 0 ? ". " : Invariant($"; missing: {Names(result.MissingPreferredSkillIds, skillName)}. "));
        }

        var targetSource = project.MinimumYears is > 0 ? "the project minimum" : "the default target";
        text.Append(c.TotalYears is { } years
            ? Invariant($"Experience: {Years(years)} years recorded against {targetSource} of {Years(c.TargetYears)} years, factor {c.Experience:0.00}. ")
            : Invariant($"Experience: total years not recorded, factor 0.00 (target {Years(c.TargetYears)} years). "));

        text.Append(project.AvailabilityRequired
            ? Invariant($"Availability: {candidate.Availability} (required by this project). ")
            : Invariant($"Availability: {candidate.Availability} (not a requirement of this project; not scored). "));

        text.Append(Invariant($"Compatibility {result.Score * 100:0.0} / 100 = required {c.RequiredContribution * 100:0.00} + preferred {c.PreferredContribution * 100:0.00} + experience {c.ExperienceContribution * 100:0.00} (rounded for display). "));
        text.Append(ScoreDisclaimer);

        var limitations = new List<string>();
        if (requiredCount == 0)
        {
            limitations.Add(NoRequiredSkillsLimitation);
        }
        else
        {
            limitations.Add(ConstantRequiredLimitation);
        }

        if (project.MinimumYears is { } min && min > 0)
        {
            limitations.Add(SaturationLimitation(min));
        }

        if (c.TotalYears is null)
        {
            limitations.Add(UnknownYearsLimitation);
        }

        if (result.TieSize > 1)
        {
            limitations.Add(TieLimitation(result.TieSize - 1));
        }

        limitations.Add(UnusedInputsLimitation);
        return new MatchExplanation(text.ToString().TrimEnd(), limitations);
    }

    private static string Names(IEnumerable<Guid> ids, Func<Guid, string> skillName) => string.Join(", ", ids.Select(skillName));

    private static string Years(decimal value) => value.ToString("0.#", CultureInfo.InvariantCulture);

    private static string Invariant(FormattableString value) => value.ToString(CultureInfo.InvariantCulture);
}
