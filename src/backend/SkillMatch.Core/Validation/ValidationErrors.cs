namespace SkillMatch.Core.Validation;

/// <summary>Field-keyed validation messages (camelCase paths such as <c>skills[2].years</c>).</summary>
public sealed class ValidationErrors
{
    private readonly Dictionary<string, List<string>> _errors = new(StringComparer.Ordinal);

    public bool IsValid => _errors.Count == 0;

    public void Add(string field, string message)
    {
        if (!_errors.TryGetValue(field, out var list))
        {
            list = [];
            _errors[field] = list;
        }

        list.Add(message);
    }

    public bool Has(string field) => _errors.ContainsKey(field);

    public IDictionary<string, string[]> ToDictionary() =>
        _errors.ToDictionary(kv => kv.Key, kv => kv.Value.ToArray(), StringComparer.Ordinal);

    public override string ToString() =>
        string.Join("; ", _errors.Select(kv => $"{kv.Key}: {string.Join(" ", kv.Value)}"));

    public void RequiredText(string field, string? value, int max)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            Add(field, "This field is required.");
            return;
        }

        MaxLength(field, value, max);
    }

    public void MaxLength(string field, string? value, int max)
    {
        if (value is not null && value.Length > max)
        {
            Add(field, $"Must be at most {max} characters (got {value.Length}). Text is never truncated.");
        }
    }

    public void Years(string field, decimal? value, decimal max)
    {
        if (value is null)
        {
            return;
        }

        if (value < 0)
        {
            Add(field, "Must be zero or greater.");
        }
        else if (value > max)
        {
            Add(field, $"Must be at most {max}.");
        }
        else if (decimal.Round(value.Value, 1) != value.Value)
        {
            Add(field, "Use at most one decimal place.");
        }
    }

    public void OneOf(string field, string? value, IReadOnlyList<string> allowed, bool required)
    {
        if (value is null)
        {
            if (required)
            {
                Add(field, $"This field is required. Allowed values: {string.Join(", ", allowed)}.");
            }

            return;
        }

        if (!allowed.Contains(value, StringComparer.Ordinal))
        {
            Add(field, $"Must be one of: {string.Join(", ", allowed)}.");
        }
    }
}
