namespace SkillMatch.Core.Matching;

/// <summary>
/// Approved tie-break order (D14, P2): ordinal comparison of the canonical lowercase hyphenated UUID text
/// (<c>xxxxxxxx-xxxx-xxxx-xxxx-xxxxxxxxxxxx</c>). This is the same order as PostgreSQL's <c>uuid</c> type and as
/// sorting the strings. It is defined on the text, so it does not depend on <see cref="Guid.CompareTo(Guid)"/>.
/// </summary>
public sealed class CanonicalUuidOrder : IComparer<Guid>
{
    public static CanonicalUuidOrder Instance { get; } = new();

    public static string Canonical(Guid id) => id.ToString("D").ToLowerInvariant();

    public int Compare(Guid x, Guid y) => string.CompareOrdinal(Canonical(x), Canonical(y));
}
