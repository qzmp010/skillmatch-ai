using SkillMatch.Core.Validation;
using SkillMatch.Infrastructure.Common;
using SkillMatch.Infrastructure.Employees;

namespace SkillMatch.Api.Endpoints;

public static class EmployeeEndpoints
{
    public static RouteGroupBuilder MapEmployeeEndpoints(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/employees").WithTags("Employees");

        group.MapGet("/", async (EmployeeService service, string? q, string? availability, Guid? skillId, bool? includeArchived, int? page, int? pageSize, CancellationToken ct) =>
                (await service.ListAsync(new EmployeeQuery(q, availability, skillId, includeArchived ?? false, page ?? 1, pageSize ?? 25), ct)).ToHttp(Results.Ok))
            .WithName("ListEmployees")
            .Produces<PagedResult<EmployeeListItemDto>>()
            .ProducesValidationProblem();

        group.MapGet("/{id:guid}", async (EmployeeService service, Guid id, CancellationToken ct) =>
                (await service.GetAsync(id, ct)).ToHttp(Results.Ok))
            .WithName("GetEmployee")
            .Produces<EmployeeDto>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapPost("/", async (EmployeeService service, EmployeeInput input, CancellationToken ct) =>
                (await service.CreateAsync(input, ct)).ToHttp(dto => Results.Created($"/api/employees/{dto.Id}", dto)))
            .WithName("CreateEmployee")
            .Produces<EmployeeDto>(StatusCodes.Status201Created)
            .ProducesValidationProblem();

        group.MapPut("/{id:guid}", async (EmployeeService service, Guid id, EmployeeInput input, CancellationToken ct) =>
                (await service.UpdateAsync(id, input, ct)).ToHttp(Results.Ok))
            .WithName("UpdateEmployee")
            .Produces<EmployeeDto>()
            .ProducesValidationProblem()
            .ProducesProblem(StatusCodes.Status404NotFound)
            .ProducesProblem(StatusCodes.Status409Conflict);

        // DELETE archives (soft delete); nothing is hard-deleted.
        group.MapDelete("/{id:guid}", async (EmployeeService service, Guid id, CancellationToken ct) =>
                (await service.ArchiveAsync(id, ct)).ToHttp(_ => Results.NoContent()))
            .WithName("ArchiveEmployee")
            .Produces(StatusCodes.Status204NoContent)
            .ProducesProblem(StatusCodes.Status404NotFound);

        return api;
    }
}
