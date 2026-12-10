using System.Text.Json;

namespace SkillMatch.Core.Extraction;

/// <summary>One raw suggestion as returned by the model (before any validation).</summary>
public sealed record RawSuggestion(string Name, string Excerpt, string Kind);

/// <summary>Result of strict parsing: either the suggestions or a reason (for logs and tests; never shown raw to users).</summary>
public sealed record ParsedExtraction(IReadOnlyList<RawSuggestion>? Suggestions, string? Error)
{
    public bool IsValid => Suggestions is not null;
}

/// <summary>
/// Strict parser for the structured-output JSON text. Independently of the provider's schema enforcement it
/// rejects: invalid JSON, a non-object root, duplicate properties, unknown or missing properties, wrong types,
/// kind values outside the enum (compared case-insensitively, normalized to lower case), and more than
/// <see cref="ExtractionPrompt.MaxSuggestions"/> items. Any violation rejects the whole response.
/// </summary>
public static class ExtractionResponseParser
{
    /// <summary>Upper bound on the JSON text accepted for parsing (far above what 4,096 output tokens can produce).</summary>
    public const int MaxJsonLength = 200_000;

    private static readonly JsonDocumentOptions DocumentOptions = new() { MaxDepth = 8, AllowTrailingCommas = false, CommentHandling = JsonCommentHandling.Disallow };

    public static ParsedExtraction Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return Fail("empty output");
        }

        if (json.Length > MaxJsonLength)
        {
            return Fail("output too large");
        }

        JsonDocument document;
        try
        {
            document = JsonDocument.Parse(json, DocumentOptions);
        }
        catch (JsonException)
        {
            return Fail("invalid JSON");
        }

        using (document)
        {
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object)
            {
                return Fail("root is not an object");
            }

            if (CheckProperties(root, ["suggestions"]) is { } rootError)
            {
                return Fail(rootError);
            }

            var array = root.GetProperty("suggestions");
            if (array.ValueKind != JsonValueKind.Array)
            {
                return Fail("suggestions is not an array");
            }

            if (array.GetArrayLength() > ExtractionPrompt.MaxSuggestions)
            {
                return Fail($"more than {ExtractionPrompt.MaxSuggestions} suggestions");
            }

            var items = new List<RawSuggestion>();
            var index = 0;
            foreach (var item in array.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                {
                    return Fail($"suggestions[{index}] is not an object");
                }

                if (CheckProperties(item, ["name", "excerpt", "kind"]) is { } itemError)
                {
                    return Fail($"suggestions[{index}]: {itemError}");
                }

                var name = item.GetProperty("name");
                var excerpt = item.GetProperty("excerpt");
                var kind = item.GetProperty("kind");
                if (name.ValueKind != JsonValueKind.String || excerpt.ValueKind != JsonValueKind.String || kind.ValueKind != JsonValueKind.String)
                {
                    return Fail($"suggestions[{index}]: a property is not a string");
                }

                var kindValue = SuggestedKinds.All.FirstOrDefault(k => string.Equals(k, kind.GetString(), StringComparison.OrdinalIgnoreCase));
                if (kindValue is null)
                {
                    return Fail($"suggestions[{index}]: kind is not an allowed value");
                }

                items.Add(new RawSuggestion(name.GetString()!, excerpt.GetString()!, kindValue));
                index++;
            }

            return new ParsedExtraction(items, null);
        }
    }

    /// <summary>Exactly the expected property names, each once (duplicates and unknown properties are errors).</summary>
    private static string? CheckProperties(JsonElement obj, string[] expected)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var property in obj.EnumerateObject())
        {
            if (!seen.Add(property.Name))
            {
                return $"duplicate property '{Short(property.Name)}'";
            }

            if (!expected.Contains(property.Name, StringComparer.Ordinal))
            {
                return $"unexpected property '{Short(property.Name)}'";
            }
        }

        var missing = expected.FirstOrDefault(e => !seen.Contains(e));
        return missing is null ? null : $"missing property '{missing}'";
    }

    private static string Short(string s) => s.Length <= 40 ? s : s[..40];

    private static ParsedExtraction Fail(string error) => new(null, error);
}
