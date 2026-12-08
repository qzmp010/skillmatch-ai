using SkillMatch.Core.Validation;

namespace SkillMatch.Infrastructure.Common;

public enum ServiceOutcome
{
    Ok,
    NotFound,
    Invalid,
    Conflict,
}

/// <summary>Outcome of an application service call, mapped to HTTP status codes by the API.</summary>
public sealed record ServiceResult<T>(ServiceOutcome Outcome, T? Value, IDictionary<string, string[]>? Errors = null, string? Message = null, Guid? ExistingId = null);

public static class ServiceResult
{
    public static ServiceResult<T> Ok<T>(T value) => new(ServiceOutcome.Ok, value);

    public static ServiceResult<T> NotFound<T>(string message) => new(ServiceOutcome.NotFound, default, Message: message);

    public static ServiceResult<T> Invalid<T>(ValidationErrors errors)
    {
        ArgumentNullException.ThrowIfNull(errors);
        return new(ServiceOutcome.Invalid, default, errors.ToDictionary());
    }

    public static ServiceResult<T> Conflict<T>(string message, Guid? existingId = null) => new(ServiceOutcome.Conflict, default, Message: message, ExistingId: existingId);
}

public sealed record PagedResult<T>(IReadOnlyList<T> Items, int Total, int Page, int PageSize);

public static class Paging
{
    public const int MaxPageSize = 100;
    public const int MaxQueryLength = 100;

    public static void Validate(ValidationErrors errors, int page, int pageSize, string? q)
    {
        ArgumentNullException.ThrowIfNull(errors);
        if (page < 1)
        {
            errors.Add("page", "Must be 1 or greater.");
        }

        if (pageSize is < 1 or > MaxPageSize)
        {
            errors.Add("pageSize", $"Must be between 1 and {MaxPageSize}.");
        }

        if (q is { Length: > MaxQueryLength })
        {
            errors.Add("q", $"Must be at most {MaxQueryLength} characters (got {q.Length}).");
        }
    }

    /// <summary>Escapes LIKE wildcards so user text is matched literally (escape character backslash).</summary>
    public static string ContainsPattern(string text) =>
        "%" + text.Replace("\\", "\\\\", StringComparison.Ordinal).Replace("%", "\\%", StringComparison.Ordinal).Replace("_", "\\_", StringComparison.Ordinal) + "%";
}
