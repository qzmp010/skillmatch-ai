using SkillMatch.Core.Skills;

namespace SkillMatch.Core.Extraction;

/// <summary>
/// Deterministic evidence checks. They are conservative filters, not semantic understanding: they cannot prove that
/// a suggestion is correct, detect every sensitive term or prevent prompt injection. Human confirmation stays essential.
/// The mention rule is mirrored in the frontend (<c>src/frontend/src/components/extraction/evidence.ts</c>) with the
/// same test vectors.
/// </summary>
public static class EvidenceText
{
    /// <summary>Collapses whitespace runs to one space and trims (AI_MATCHING_SPEC evidence rule). Case is kept.</summary>
    public static string Normalize(string text) => SkillNameNormalizer.Clean(text ?? string.Empty)!;

    /// <summary>The evidence rule: the normalized excerpt is an exact, case-sensitive, ordinal substring of the normalized source.</summary>
    public static bool IsInSource(string excerpt, string source)
    {
        var e = Normalize(excerpt);
        return e.Length > 0 && Normalize(source).Contains(e, StringComparison.Ordinal);
    }

    /// <summary>
    /// Mention rule: the excerpt names the skill (case-insensitive, whitespace-normalized) at token boundaries.
    /// A neighbouring letter, digit, '_', '+' or '#' breaks the boundary, and so does a '.' directly followed by a
    /// letter or digit. So "Java" is not mentioned by "JavaScript", "C" not by "C#" or "C++", and "Node" not by
    /// "Node.js", while "Java." at the end of a sentence still counts.
    /// </summary>
    public static bool Mentions(string excerpt, string name) => MentionPositions(excerpt, name).Count > 0;

    /// <summary>True when the excerpt mentions any of the names (for example a canonical name or one of its aliases).</summary>
    public static bool MentionsAny(string excerpt, IEnumerable<string> names)
    {
        ArgumentNullException.ThrowIfNull(names);
        return names.Any(n => Mentions(excerpt, n));
    }

    /// <summary>Start indexes (in the normalized excerpt) of every boundary-respecting mention of the name.</summary>
    public static IReadOnlyList<(int Start, int Length)> MentionPositions(string excerpt, string name)
    {
        var text = Normalize(excerpt);
        var needle = Normalize(name);
        var found = new List<(int, int)>();
        if (needle.Length == 0 || text.Length < needle.Length)
        {
            return found;
        }

        for (var i = text.IndexOf(needle, StringComparison.OrdinalIgnoreCase); i >= 0; i = text.IndexOf(needle, i + 1, StringComparison.OrdinalIgnoreCase))
        {
            if (BoundaryBefore(text, i) && BoundaryAfter(text, i + needle.Length))
            {
                found.Add((i, needle.Length));
            }
        }

        return found;
    }

    private static bool IsWordChar(char c) => char.IsLetterOrDigit(c) || c is '_' or '+' or '#';

    private static bool BoundaryBefore(string text, int start)
    {
        if (start == 0)
        {
            return true;
        }

        var prev = text[start - 1];
        if (IsWordChar(prev))
        {
            return false;
        }

        // "ASP.NET": a '.' preceded by a letter or digit joins the tokens.
        return !(prev == '.' && start >= 2 && char.IsLetterOrDigit(text[start - 2]));
    }

    private static bool BoundaryAfter(string text, int end)
    {
        if (end >= text.Length)
        {
            return true;
        }

        var next = text[end];
        if (IsWordChar(next))
        {
            return false;
        }

        // "Node.js": a '.' followed by a letter or digit joins the tokens; "Java." at a sentence end does not.
        return !(next == '.' && end + 1 < text.Length && char.IsLetterOrDigit(text[end + 1]));
    }
}
