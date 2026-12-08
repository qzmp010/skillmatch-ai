using SkillMatch.Infrastructure.Matching;

namespace SkillMatch.Api.Endpoints;

public static class MatchEndpoints
{
    public static RouteGroupBuilder MapMatchEndpoints(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/matches").WithTags("Matches");

        group.MapGet("/options", (MatchingService service) => Results.Ok(service.GetOptions()))
            .WithName("GetMatchOptions")
            .Produces<MatchOptionsDto>();

        group.MapPost("/", async (MatchingService service, MatchRequest request, CancellationToken ct) =>
                (await service.RunAsync(request, ct)).ToHttp(Results.Ok))
            .WithName("RunMatch")
            .Produces<MatchResponse>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status501NotImplemented)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        return api;
    }
}
