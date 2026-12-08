using SkillMatch.Core.Validation;
using SkillMatch.Infrastructure.Catalog;

namespace SkillMatch.Api.Endpoints;

public static class SkillEndpoints
{
    public static RouteGroupBuilder MapSkillEndpoints(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/skills").WithTags("Skills");

        group.MapGet("/", async (SkillCatalogService service, string? q, CancellationToken ct) =>
                (await service.SearchAsync(q, ct)).ToHttp(Results.Ok))
            .WithName("SearchSkills")
            .Produces<IReadOnlyList<SkillDto>>()
            .ProducesValidationProblem();

        group.MapPost("/", async (SkillCatalogService service, SkillInput input, CancellationToken ct) =>
                (await service.CreateAsync(input, ct)).ToHttp(dto => Results.Created($"/api/skills/{dto.Id}", dto)))
            .WithName("CreateSkill")
            .Produces<SkillDto>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapPost("/{id:guid}/aliases", async (SkillCatalogService service, Guid id, SkillAliasInput input, CancellationToken ct) =>
                (await service.AddAliasAsync(id, input, ct)).ToHttp(dto => Results.Created($"/api/skills/{dto.Id}", dto)))
            .WithName("AddSkillAlias")
            .Produces<SkillDto>(StatusCodes.Status201Created)
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        return api;
    }
}
