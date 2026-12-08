using SkillMatch.Core.Validation;
using SkillMatch.Infrastructure.Common;
using SkillMatch.Infrastructure.Projects;

namespace SkillMatch.Api.Endpoints;

public static class ProjectEndpoints
{
    public static RouteGroupBuilder MapProjectEndpoints(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/projects").WithTags("Projects");

        group.MapGet("/", async (ProjectService service, string? q, string? status, bool? includeArchived, int? page, int? pageSize, CancellationToken ct) =>
                (await service.ListAsync(new ProjectQuery(q, status, includeArchived ?? false, page ?? 1, pageSize ?? 25), ct)).ToHttp(Results.Ok))
            .WithName("ListProjects")
            .Produces<PagedResult<ProjectListItemDto>>()
            .ProducesValidationProblem();

        group.MapGet("/{id:guid}", async (ProjectService service, Guid id, CancellationToken ct) =>
                (await service.GetAsync(id, ct)).ToHttp(Results.Ok))
            .WithName("GetProject")
            .Produces<ProjectDto>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/", async (ProjectService service, ProjectInput input, CancellationToken ct) =>
                (await service.CreateAsync(input, ct)).ToHttp(dto => Results.Created($"/api/projects/{dto.Id}", dto)))
            .WithName("CreateProject")
            .Produces<ProjectDto>(StatusCodes.Status201Created)
            .ProducesValidationProblem();

        group.MapPut("/{id:guid}", async (ProjectService service, Guid id, ProjectInput input, CancellationToken ct) =>
                (await service.UpdateAsync(id, input, ct)).ToHttp(Results.Ok))
            .WithName("UpdateProject")
            .Produces<ProjectDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        group.MapDelete("/{id:guid}", async (ProjectService service, Guid id, CancellationToken ct) =>
                (await service.ArchiveAsync(id, ct)).ToHttp(_ => Results.NoContent()))
            .WithName("ArchiveProject")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return api;
    }
}
