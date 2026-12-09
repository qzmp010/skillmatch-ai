using SkillMatch.Infrastructure.Embeddings;

namespace SkillMatch.Api.Endpoints;

/// <summary><c>POST /api/embeddings/refresh</c> body. Omit both fields for a bulk refresh of stale/missing vectors.</summary>
public sealed record EmbeddingRefreshRequest(string? EntityType, Guid? EntityId);

public static class EmbeddingEndpoints
{
    public static RouteGroupBuilder MapEmbeddingEndpoints(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/embeddings").WithTags("Embeddings");

        group.MapPost("/refresh", async (EmbeddingService service, EmbeddingRefreshRequest? request, CancellationToken ct) =>
                (await service.RefreshAsync(request?.EntityType, request?.EntityId, ct)).ToHttp(Results.Ok))
            .WithName("RefreshEmbeddings")
            .Produces<EmbeddingRefreshReport>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict)
            .ProducesProblem(StatusCodes.Status503ServiceUnavailable);

        return api;
    }
}
