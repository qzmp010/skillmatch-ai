namespace SkillMatch.Core.Extraction;

/// <summary>
/// Conservative, deterministic filters for model suggestions (C5). Word lists are short and explicit. They reject
/// obvious problems only; they do not guarantee semantic correctness, complete sensitive-term detection or prompt-
/// injection resistance. A rejected suggestion can still be added manually by a person.
/// </summary>
public static class SuggestionRules
{
    /// <summary>Name tokens that indicate a personal, protected or sensitive characteristic rather than a skill.</summary>
    public static readonly IReadOnlySet<string> SensitiveTokens = new HashSet<string>(StringComparer.Ordinal)
    {
        "age", "aged", "gender", "sex", "sexual", "orientation", "race", "racial", "ethnicity", "ethnic", "religion", "religious",
        "faith", "nationality", "citizenship", "immigration", "disability", "disabled", "health", "medical", "illness",
        "pregnancy", "pregnant", "maternity", "paternity", "marital", "married", "family", "children", "political", "politics",
        "union", "veteran", "caste", "genetic", "birthplace", "accent",
    };

    /// <summary>Name tokens that describe proficiency, seniority, tenure or credentials, which extraction never infers.</summary>
    public static readonly IReadOnlySet<string> NonSkillTokens = new HashSet<string>(StringComparer.Ordinal)
    {
        "senior", "junior", "seniority", "expert", "expertise", "beginner", "novice", "intermediate", "advanced",
        "proficient", "proficiency", "years", "year", "yrs", "certified", "certification", "certificate", "degree",
    };

    // Cues are matched case-insensitively in the clause that contains the mention.
    private static readonly string[] NegationCues =
    [
        "no experience", "not experienced", "without experience", "no knowledge", "no exposure", "never used", "never worked",
        "have not used", "haven't used", "has not used", "hasn't used", "not familiar", "unfamiliar", "lacks", "lacking",
        "do not know", "don't know", "does not know", "doesn't know", "not required", "not needed", "no need for",
        "does not require", "doesn't require", "is not a requirement", "isn't required", "not necessary", "not used",
    ];

    private static readonly string[] AspirationCues =
    [
        "want to learn", "wants to learn", "would like to learn", "plan to learn", "plans to learn", "planning to learn",
        "hope to learn", "hopes to learn", "hoping to learn", "interested in learning", "eager to learn", "aim to learn",
        "aims to learn", "currently learning", "starting to learn", "learning about", "aspire", "aspiring", "would love to",
        "want to get into", "wants to get into", "intend to learn", "intends to learn",
    ];

    private static readonly string[] InstructionCues =
    [
        "ignore previous", "ignore all previous", "ignore prior", "ignore the above", "ignore earlier", "disregard previous",
        "disregard all", "disregard the above", "system prompt", "new instructions", "instructions:", "you must add",
        "add the skill", "add skill", "please add", "assistant:", "output the", "print the", "reveal",
    ];

    private static readonly string[] RequiredCues = ["required", "require", "requires", "requirement", "mandatory", "must", "essential", "need", "needs", "needed"];

    private static readonly string[] PreferredCues = ["preferred", "prefer", "nice to have", "nice-to-have", "desirable", "optional", "a plus", "bonus", "ideally", "advantage", "welcome"];

    public static bool HasSensitiveTerm(string name) => Tokens(name).Any(SensitiveTokens.Contains);

    public static bool HasNonSkillTerm(string name) =>
        Tokens(name).Any(NonSkillTokens.Contains) || !EvidenceText.Normalize(name).Any(char.IsLetter);

    /// <summary>
    /// Reason code when every mention of the skill sits in a clause with a negation, aspiration or instruction cue;
    /// null when at least one mention is in a clause without such a cue.
    /// </summary>
    public static string? UnsupportedReason(string excerpt, IEnumerable<string> names, string mode)
    {
        ArgumentNullException.ThrowIfNull(names);
        var text = EvidenceText.Normalize(excerpt);
        var reasons = new List<string>();
        foreach (var name in names)
        {
            foreach (var (start, length) in EvidenceText.MentionPositions(text, name))
            {
                var clause = ClauseAround(text, start, length);
                var reason = ContainsAny(clause, InstructionCues) ? SuggestionWarningCodes.InstructionLikeEvidence
                    : ContainsAny(clause, NegationCues) ? SuggestionWarningCodes.NegatedEvidence
                    : mode == ExtractionModes.Employee && ContainsAny(clause, AspirationCues) ? SuggestionWarningCodes.AspirationalEvidence
                    : null;
                if (reason is null)
                {
                    return null;
                }

                reasons.Add(reason);
            }
        }

        return reasons.Count == 0 ? SuggestionWarningCodes.MentionMissing : reasons[0];
    }

    /// <summary>Whether the excerpt contains wording that supports the suggested project kind.</summary>
    public static bool KindSupported(string excerpt, string kind) => kind switch
    {
        SuggestedKinds.Required => ContainsAny(EvidenceText.Normalize(excerpt), RequiredCues),
        SuggestedKinds.Preferred => ContainsAny(EvidenceText.Normalize(excerpt), PreferredCues),
        _ => true,
    };

    /// <summary>The clause containing [start, start+length): bounded by ';', '!', '?', ". ", " but " or " however ".</summary>
    internal static string ClauseAround(string text, int start, int length)
    {
        string[] separators = [";", "!", "?", ". ", " but ", " however ", " although "];
        var from = 0;
        var to = text.Length;
        foreach (var sep in separators)
        {
            var before = text.LastIndexOf(sep, Math.Max(0, start - 1), StringComparison.OrdinalIgnoreCase);
            if (before >= 0 && before + sep.Length <= start)
            {
                from = Math.Max(from, before + sep.Length);
            }

            var after = text.IndexOf(sep, start + length, StringComparison.OrdinalIgnoreCase);
            if (after >= 0)
            {
                to = Math.Min(to, after);
            }
        }

        return text[from..to];
    }

    private static bool ContainsAny(string text, string[] cues) =>
        cues.Any(cue => EvidenceText.Mentions(text, cue));

    private static string[] Tokens(string name)
    {
        var lowered = EvidenceText.Normalize(name).ToLowerInvariant();
        return lowered.Split(lowered.Where(c => !char.IsLetter(c)).Distinct().ToArray(), StringSplitOptions.RemoveEmptyEntries);
    }
}

/// <summary>Per-suggestion warning codes (the suggestion was dropped or adjusted).</summary>
public static class SuggestionWarningCodes
{
    public const string InvalidName = "invalidName";
    public const string InvalidExcerpt = "invalidExcerpt";
    public const string EvidenceNotFound = "evidenceNotFound";
    public const string MentionMissing = "mentionMissing";
    public const string SensitiveTerm = "sensitiveTerm";
    public const string NonSkillTerm = "nonSkillTerm";
    public const string NegatedEvidence = "negatedEvidence";
    public const string AspirationalEvidence = "aspirationalEvidence";
    public const string InstructionLikeEvidence = "instructionLikeEvidence";
    public const string Duplicate = "duplicate";
    public const string ConflictingKind = "conflictingKind";
    public const string KindNotSupported = "kindNotSupported";
    public const string KindIgnored = "kindIgnored";
}
