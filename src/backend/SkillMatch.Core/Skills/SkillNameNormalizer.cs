using System.Text;

namespace SkillMatch.Core.Skills;

/// <summary>
/// Deterministic skill name normalization (DATABASE_SCHEMA): trim, collapse whitespace, invariant case fold.
/// Meaningful punctuation is kept, so "C#", "C++", ".NET" and "Node.js" stay distinct, and "Java" and
/// "JavaScript" are different skills. No fuzzy matching or inference.
/// </summary>
public static class SkillNameNormalizer
{
    /// <summary>Trims and collapses internal whitespace runs to one space; keeps case. Null stays null.</summary>
    public static string? Clean(string? value)
    {
        if (value is null)
        {
            return null;
        }

        var sb = new StringBuilder(value.Length);
        var pendingSpace = false;
        foreach (var ch in value)
        {
            if (char.IsWhiteSpace(ch))
            {
                pendingSpace = sb.Length > 0;
                continue;
            }

            if (pendingSpace)
            {
                sb.Append(' ');
                pendingSpace = false;
            }

            sb.Append(ch);
        }

        return sb.ToString();
    }

    /// <summary>Lookup key: <see cref="Clean"/> plus invariant lower-casing.</summary>
    public static string Normalize(string value)
    {
        ArgumentNullException.ThrowIfNull(value);
        return Clean(value)!.ToLowerInvariant();
    }
}
