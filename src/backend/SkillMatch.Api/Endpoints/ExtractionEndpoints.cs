using SkillMatch.Infrastructure.Extraction;

namespace SkillMatch.Api.Endpoints;

public static class ExtractionEndpoints
{
    /// <summary>Client closed request (no response is read by anyone).</summary>
    private const int ClientClosedRequest = 499;

    public static RouteGroupBuilder MapExtractionEndpoints(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/ai").WithTags("AI extraction");

        group.MapGet("/status", (SkillExtractionService service) => Results.Ok(service.GetStatus()))
            .WithName("GetExtractionStatus")
            .Produces<ExtractionStatusDto>();

        group.MapPost("/extract-skills", async (SkillExtractionService service, ExtractionRequest request, CancellationToken ct) =>
            {
                ExtractionResult result;
                try
                {
                    result = await service.ExtractAsync(request, ct);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested)
                {
                    return Results.StatusCode(ClientClosedRequest);
                }

                if (result.Response is { } response)
                {
                    return Results.Ok(response);
                }

                if (result.ValidationErrors is { } errors)
                {
                    return Results.ValidationProblem(errors, title: "One or more fields are invalid.");
                }

                var failure = result.Failure!;
                var extensions = new Dictionary<string, object?> { ["code"] = failure.Code };
                if (failure.RetryAfterSeconds is { } retry)
                {
                    extensions["retryAfterSeconds"] = retry;
                }

                if (failure.Usage is not null)
                {
                    extensions["usage"] = failure.Usage;
                }

                if (failure.Cost is not null)
                {
                    extensions["cost"] = failure.Cost;
                }

                return Results.Problem(statusCode: failure.Status, title: failure.Message, extensions: extensions);
            })
            .WithName("ExtractSkills")
            .Produces<ExtractionResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status429TooManyRequests)
            .ProducesProblem(StatusCodes.Status502BadGateway)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable)
            .ProducesProblem(StatusCodes.Status504GatewayTimeout);

        return api;
    }
}
