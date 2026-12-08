using SkillMatch.Infrastructure.Common;

namespace SkillMatch.Api.Endpoints;

/// <summary>Maps service outcomes to HTTP results: 400 ValidationProblem, 404/409 ProblemDetails. No exception details.</summary>
internal static class ResultMapping
{
    public static IResult ToHttp<T>(this ServiceResult<T> result, Func<T, IResult> ok) => result.Outcome switch
    {
        ServiceOutcome.Ok => ok(result.Value!),
        ServiceOutcome.Invalid => Results.ValidationProblem(result.Errors!, title: "One or more fields are invalid."),
        ServiceOutcome.NotFound => Results.Problem(statusCode: StatusCodes.Status404NotFound, title: result.Message ?? "Not found."),
        ServiceOutcome.Conflict => Results.Problem(
            statusCode: StatusCodes.Status409Conflict,
            title: result.Message ?? "Conflict.",
            extensions: result.ExistingId is { } id ? new Dictionary<string, object?> { ["existingSkillId"] = id } : null),
        _ => Results.Problem(statusCode: StatusCodes.Status500InternalServerError),
    };
}
