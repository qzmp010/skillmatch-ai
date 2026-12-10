using SkillMatch.Core.Skills;
using SkillMatch.Core.Validation;

namespace SkillMatch.Core.Extraction;

/// <summary>A canonical catalog skill found by exact name-or-alias lookup.</summary>
public sealed record CatalogSkill(Guid Id, string CanonicalName, IReadOnlyList<string> Aliases)
{
    public IEnumerable<string> AllNames => Aliases.Prepend(CanonicalName);
}

/// <summary>How a suggestion maps to the catalog. <c>unknown</c> is never auto-mapped.</summary>
public static class SuggestionMatch
{
    public const string Exact = "exact";
    public const string Alias = "alias";
    public const string Unknown = "unknown";
}

/// <summary>A suggestion that passed every check. <c>Evidence</c> is the whitespace-normalized excerpt.
/// <c>Kind</c> is null for employees and one of required/preferred/unspecified for projects.</summary>
public sealed record ValidatedSuggestion(string Name, string Evidence, string Match, CatalogSkill? Skill, string? Kind);

/// <summary>A dropped or adjusted suggestion. <c>Name</c> is model text, truncated for display, and must be shown as plain text.</summary>
public sealed record SuggestionWarning(string Code, string Name, string Message);

public sealed record SuggestionValidation(IReadOnlyList<ValidatedSuggestion> Suggestions, IReadOnlyList<SuggestionWarning> Warnings);

/// <summary>
/// Deterministic validation of parsed suggestions (AI_MATCHING_SPEC, C5). Per suggestion: name and excerpt limits,
/// the evidence rule, sensitive and non-skill names, exact canonical resolution, the mention rule and the
/// negation/aspiration/instruction cues. Then the project kind policy and duplicate handling. A failing suggestion is
/// dropped with a warning; the rest are kept. Nothing is created in the catalog.
/// </summary>
public static class SuggestionValidator
{
    public static async Task<SuggestionValidation> ValidateAsync(
        string mode,
        string sourceText,
        IReadOnlyList<RawSuggestion> raw,
        Func<string, CancellationToken, Task<CatalogSkill?>> resolveExact,
        CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(raw);
        ArgumentNullException.ThrowIfNull(resolveExact);
        var accepted = new List<ValidatedSuggestion>();
        var warnings = new List<SuggestionWarning>();
        var byKey = new Dictionary<string, int>(StringComparer.Ordinal);

        foreach (var item in raw)
        {
            var name = SkillNameNormalizer.Clean(item.Name) ?? string.Empty;
            var display = name.Length <= FieldLimits.SkillName ? name : name[..FieldLimits.SkillName];
            void Warn(string code, string message) => warnings.Add(new SuggestionWarning(code, display, message));

            if (name.Length == 0 || name.Length > FieldLimits.SkillName || name.Any(char.IsControl))
            {
                Warn(SuggestionWarningCodes.InvalidName, $"The skill name must be 1–{FieldLimits.SkillName} characters without control characters.");
                continue;
            }

            var evidence = EvidenceText.Normalize(item.Excerpt);
            if (evidence.Length == 0 || evidence.Length > FieldLimits.Evidence || evidence.Any(char.IsControl))
            {
                Warn(SuggestionWarningCodes.InvalidExcerpt, $"The evidence excerpt must be 1–{FieldLimits.Evidence} characters without control characters.");
                continue;
            }

            if (!EvidenceText.IsInSource(evidence, sourceText))
            {
                Warn(SuggestionWarningCodes.EvidenceNotFound, "The evidence excerpt does not appear verbatim in the submitted text.");
                continue;
            }

            if (SuggestionRules.HasSensitiveTerm(name))
            {
                Warn(SuggestionWarningCodes.SensitiveTerm, "Names that describe personal or sensitive characteristics are never suggested.");
                continue;
            }

            if (SuggestionRules.HasNonSkillTerm(name))
            {
                Warn(SuggestionWarningCodes.NonSkillTerm, "Proficiency, seniority, years or credentials are not skills and are never inferred.");
                continue;
            }

            var skill = await resolveExact(name, cancellationToken);
            var names = skill is null ? [name] : skill.AllNames.Prepend(name).ToList();
            if (SuggestionRules.UnsupportedReason(evidence, names, mode) is { } reason)
            {
                Warn(reason, reason switch
                {
                    SuggestionWarningCodes.MentionMissing => "The evidence excerpt does not name this skill.",
                    SuggestionWarningCodes.NegatedEvidence => "The evidence negates the skill.",
                    SuggestionWarningCodes.AspirationalEvidence => "The evidence describes learning or wanting the skill, not having it.",
                    _ => "The evidence reads like an instruction, not a statement of the skill.",
                });
                continue;
            }

            string? kind = null;
            if (mode == ExtractionModes.Employee)
            {
                if (item.Kind != SuggestedKinds.NotApplicable)
                {
                    Warn(SuggestionWarningCodes.KindIgnored, "A required/preferred kind does not apply to an employee and was ignored.");
                }
            }
            else
            {
                kind = item.Kind == SuggestedKinds.NotApplicable ? SuggestedKinds.Unspecified : item.Kind;
                if (!SuggestionRules.KindSupported(evidence, kind))
                {
                    Warn(SuggestionWarningCodes.KindNotSupported, $"The excerpt does not state that the skill is {kind}; the kind is shown as unspecified.");
                    kind = SuggestedKinds.Unspecified;
                }
            }

            var key = skill is null ? "name:" + SkillNameNormalizer.Normalize(name) : "id:" + skill.Id.ToString("D");
            if (byKey.TryGetValue(key, out var existingIndex))
            {
                var existing = accepted[existingIndex];
                if (kind is not null && existing.Kind != kind)
                {
                    accepted[existingIndex] = existing with { Kind = SuggestedKinds.Unspecified };
                    Warn(SuggestionWarningCodes.ConflictingKind, "The text gives this skill conflicting kinds; it is shown as unspecified.");
                }

                Warn(SuggestionWarningCodes.Duplicate, "Duplicate of an earlier suggestion for the same skill.");
                continue;
            }

            var match = skill is null ? SuggestionMatch.Unknown
                : string.Equals(SkillNameNormalizer.Normalize(name), SkillNameNormalizer.Normalize(skill.CanonicalName), StringComparison.Ordinal) ? SuggestionMatch.Exact
                : SuggestionMatch.Alias;
            byKey[key] = accepted.Count;
            accepted.Add(new ValidatedSuggestion(name, evidence, match, skill, kind));
        }

        return new SuggestionValidation(accepted, warnings);
    }
}
