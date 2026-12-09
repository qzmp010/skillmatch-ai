using System.Security.Cryptography;
using System.Text;

namespace SkillMatch.Core.Embeddings;

/// <summary>
/// Embedding template <c>tmpl-v1</c> (D18, approved 14a). Prompt roles follow the EmbeddingGemma model card
/// (verified 2026-12-08 at https://gemma.ai/models/embeddinggemma/model-card-v1/, the target of
/// ai.google.dev/gemma/docs/embeddinggemma/model_card): query <c>task: search result | query: {content}</c>,
/// document <c>title: {title | "none"} | text: {content}</c>. The approved template uses <c>title: none</c>.
/// Do not change these strings without a new template version and owner approval.
/// </summary>
public static class EmbeddingTemplate
{
    public const string Version = "tmpl-v1";
    public const string DocumentRole = "document";
    public const string QueryRole = "query";
    public const string DocumentPrefix = "title: none | text: ";
    public const string QueryPrefix = "task: search result | query: ";
}

/// <summary>Professional employee fields that enter the embedding. Names, department, availability, years,
/// certifications and proficiency are deliberately excluded.</summary>
public sealed record EmployeeEmbeddingSource(string Title, string Summary, string ExperienceText, IReadOnlyCollection<string> SkillNames);

/// <summary>Project fields that enter the query embedding. The project name and settings are excluded.</summary>
public sealed record ProjectEmbeddingSource(string Description, IReadOnlyCollection<string> RequiredSkillNames, IReadOnlyCollection<string> PreferredSkillNames);

/// <summary>The exact text sent to the model (prefix included), its prompt role and its SHA-256 (lowercase hex).</summary>
public sealed record CanonicalEmbeddingInput(string Role, string Text, string InputHash);

/// <summary>
/// Deterministic canonical serialization. Inside each field every whitespace run becomes one space and the field
/// is trimmed; fields are joined with <c>\n</c>; skill lists are canonical names sorted ordinally and joined
/// with ", " (an empty list is <c>none</c>). The hash covers the exact UTF-8 string sent, including the prefix,
/// so any field edit or canonical skill rename changes it.
/// </summary>
public static class CanonicalText
{
    public static CanonicalEmbeddingInput ForEmployee(EmployeeEmbeddingSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var content = string.Join('\n',
            "Title: " + NormalizeWhitespace(source.Title),
            "Summary: " + NormalizeWhitespace(source.Summary),
            "Experience: " + NormalizeWhitespace(source.ExperienceText),
            "Skills: " + SkillList(source.SkillNames));
        return Create(EmbeddingTemplate.DocumentRole, EmbeddingTemplate.DocumentPrefix + content);
    }

    public static CanonicalEmbeddingInput ForProject(ProjectEmbeddingSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        var content = string.Join('\n',
            "Description: " + NormalizeWhitespace(source.Description),
            "Required skills: " + SkillList(source.RequiredSkillNames),
            "Preferred skills: " + SkillList(source.PreferredSkillNames));
        return Create(EmbeddingTemplate.QueryRole, EmbeddingTemplate.QueryPrefix + content);
    }

    public static string NormalizeWhitespace(string? value)
    {
        if (string.IsNullOrEmpty(value))
        {
            return string.Empty;
        }

        var builder = new StringBuilder(value.Length);
        var pendingSpace = false;
        foreach (var ch in value)
        {
            if (char.IsWhiteSpace(ch))
            {
                pendingSpace = builder.Length > 0;
                continue;
            }

            if (pendingSpace)
            {
                builder.Append(' ');
                pendingSpace = false;
            }

            builder.Append(ch);
        }

        return builder.ToString();
    }

    public static string Sha256Hex(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(text)));
    }

    private static string SkillList(IReadOnlyCollection<string> names)
    {
        var normalized = (names ?? []).Select(NormalizeWhitespace).Where(n => n.Length > 0).Distinct(StringComparer.Ordinal)
            .Order(StringComparer.Ordinal).ToList();
        return normalized.Count == 0 ? "none" : string.Join(", ", normalized);
    }

    private static CanonicalEmbeddingInput Create(string role, string text) => new(role, text, Sha256Hex(text));
}
