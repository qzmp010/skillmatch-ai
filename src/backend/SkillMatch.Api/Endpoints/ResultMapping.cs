using SkillMatch.Infrastructure.Common;

namespace SkillMatch.Api.Endpoints;

/// <summary>Maps service outcomes to HTTP results: 400 ValidationProblem, 404/409/501/503 ProblemDetails. No exception details.
/// A machine-readable <c>code</c> extension is added when the service supplies one.</summary>
internal static class ResultMapping
{
    public static IResult ToHttp<T>(this ServiceResult<T> result, Func<T, IResult> ok) => result.Outcome switch
    {
        ServiceOutcome.Ok => ok(result.Value!),
        ServiceOutcome.Invalid => Results.ValidationProblem(result.Errors!, title: "One or more fields are invalid."),
        ServiceOutcome.NotFound => Problem(result, StatusCodes.Status404NotFound, "Not found."),
        ServiceOutcome.Conflict => Problem(result, StatusCodes.Status409Conflict, "Conflict."),
        ServiceOutcome.NotImplemented => Problem(result, StatusCodes.Status501NotImplemented, "Not implemented."),
        ServiceOutcome.Unavailable => Problem(result, StatusCodes.Status503ServiceUnavailable, "Service unavailable."),
        _ => Results.Problem(statusCode: StatusCodes.Status500InternalServerError),
    };

    private static IResult Problem<T>(ServiceResult<T> result, int status, string fallbackTitle)
    {
        var extensions = new Dictionary<string, object?>();
        if (result.ExistingId is { } id)
        {
            extensions["existingSkillId"] = id;
        }

        if (result.Code is { } code)
        {
            extensions["code"] = code;
        }

        return Results.Problem(statusCode: status, title: result.Message ?? fallbackTitle, extensions: extensions.Count == 0 ? null : extensions);
    }
}
