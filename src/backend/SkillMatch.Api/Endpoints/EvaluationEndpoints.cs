using SkillMatch.Core.Evaluation;
using SkillMatch.Infrastructure.Evaluation;

namespace SkillMatch.Api.Endpoints;

/// <summary>
/// Read-only evaluation results (API_SPEC; D15, D89). Lists and returns persisted run artifacts from
/// <c>artifacts/evaluation/</c>. There is no endpoint that runs, freezes or modifies an evaluation.
/// </summary>
public static class EvaluationEndpoints
{
    public static RouteGroupBuilder MapEvaluationEndpoints(this RouteGroupBuilder api)
    {
        var group = api.MapGroup("/evaluations").WithTags("Evaluation (read-only)");

        group.MapGet("", (EvaluationResultsReader reader) => Results.Ok(reader.List()))
            .WithName("ListEvaluations")
            .Produces<IReadOnlyList<EvaluationRunListItem>>();

        group.MapGet("/extraction-smoke", (EvaluationResultsReader reader) =>
                reader.ExtractionSmoke() is { } record ? Results.Ok(record) : Results.Problem(statusCode: 404, title: "No extraction smoke-test record."))
            .WithName("GetExtractionSmokeRecord")
            .Produces<ExtractionSmokeRecord>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        group.MapGet("/{runId}", (string runId, EvaluationResultsReader reader) =>
                reader.Get(runId) is { } summary ? Results.Ok(summary) : Results.Problem(statusCode: 404, title: "Evaluation run not found."))
            .WithName("GetEvaluation")
            .Produces<EvaluationSummary>()
            .ProducesProblem(StatusCodes.Status404NotFound);

        return api;
    }
}
