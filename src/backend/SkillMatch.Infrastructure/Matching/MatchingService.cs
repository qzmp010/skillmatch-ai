using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using SkillMatch.Core.Domain;
using SkillMatch.Core.Matching;
using SkillMatch.Core.Validation;
using SkillMatch.Infrastructure.Common;
using SkillMatch.Infrastructure.Persistence;

namespace SkillMatch.Infrastructure.Matching;

/// <summary>
/// Interactive matching (SM-03: baseline only). Loads the project and all non-archived employees, then delegates
/// to the pure <see cref="BaselineScorer"/> and <see cref="MatchExplanationBuilder"/>.
/// Its only dependencies are the database context and the held-out guard: it has no Ollama, Claude or HTTP
/// client, so baseline matching cannot make an external AI call.
/// </summary>
public sealed class MatchingService(SkillMatchDbContext db, HeldOutProjectGuard guard)
{
    public const int DefaultTopK = 5;
    public const int MaxTopK = 20;

    public MatchOptionsDto GetOptions() => new(
        ScoringV1.Version,
        EligibilityRules.Version,
        DefaultTopK,
        MaxTopK,
        MatchStrategy.All.Select(s => MatchStrategy.Implemented.Contains(s)
            ? new StrategyOptionDto(s, true, null)
            : new StrategyOptionDto(s, false, "Available from SM-04.")).ToList(),
        new HeldOutGuardDto(true, guard.IsValid ? "valid" : "invalid", guard.Error, guard.LockedProjectIds));

    public async Task<ServiceResult<MatchResponse>> RunAsync(MatchRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var total = Stopwatch.StartNew();

        var errors = Validate(request);
        if (!errors.IsValid)
        {
            return ServiceResult.Invalid<MatchResponse>(errors);
        }

        var strategy = request.Strategy!;
        if (!MatchStrategy.Implemented.Contains(strategy))
        {
            return ServiceResult.NotImplemented<MatchResponse>(
                $"Strategy '{strategy}' is recognized but not implemented yet (available from SM-04).", MatchErrorCodes.StrategyNotImplemented);
        }

        // The guard runs before any data is loaded, for every strategy.
        var projectId = request.ProjectId!.Value;
        switch (guard.Check(projectId))
        {
            case HeldOutDecision.GuardUnavailable:
                return ServiceResult.Unavailable<MatchResponse>(
                    "Matching is unavailable: the held-out evaluation guard configuration is invalid (fail closed). See the API log.",
                    MatchErrorCodes.HeldOutGuardUnavailable);
            case HeldOutDecision.Locked:
                return ServiceResult.Conflict<MatchResponse>(
                    "This is a held-out test project. Interactive ranking is locked to keep the evaluation and the blind label review independent.",
                    code: MatchErrorCodes.HeldOutProjectLocked);
            case HeldOutDecision.Allowed:
                break;
            default:
                throw new UnreachableException();
        }

        var project = await db.Projects.AsNoTracking()
            .Where(p => p.Id == projectId)
            .Select(p => new
            {
                p.Id, p.Name, p.MinimumYears, p.AvailabilityRequired, p.ArchivedAt,
                Skills = p.Skills.Select(s => new { s.SkillId, s.Kind, s.Skill!.CanonicalName }).ToList(),
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (project is null)
        {
            return ServiceResult.NotFound<MatchResponse>("Project not found.");
        }

        if (project.ArchivedAt is not null)
        {
            return ServiceResult.Conflict<MatchResponse>("Archived projects cannot be matched.", code: MatchErrorCodes.ProjectArchived);
        }

        var employees = await db.Employees.AsNoTracking()
            .Where(e => e.ArchivedAt == null)
            .Select(e => new
            {
                e.Id, e.DisplayName, e.TotalYears, e.Availability,
                Skills = e.Skills.Select(s => new { s.SkillId, s.Source, s.Evidence, s.Skill!.CanonicalName }).ToList(),
            })
            .ToListAsync(cancellationToken);

        var scoring = Stopwatch.StartNew();
        var matchProject = new MatchProject(
            project.Id,
            project.Skills.Where(s => s.Kind == SkillKind.Required).Select(s => s.SkillId).ToList(),
            project.Skills.Where(s => s.Kind == SkillKind.Preferred).Select(s => s.SkillId).ToList(),
            project.MinimumYears,
            project.AvailabilityRequired);
        var candidates = employees.ToDictionary(
            e => e.Id,
            e => new EligibilityCandidate(e.Id, e.Skills.Select(s => s.SkillId).ToHashSet(), e.TotalYears, e.Availability, Archived: false));
        var ranking = BaselineScorer.Rank(matchProject, candidates.Values.ToList());

        var skillNames = project.Skills.ToDictionary(s => s.SkillId, s => s.CanonicalName);
        var kinds = project.Skills.ToDictionary(s => s.SkillId, s => s.Kind);
        var employeesById = employees.ToDictionary(e => e.Id);
        var k = request.TopK ?? DefaultTopK;
        var results = ranking.Results.Take(k).Select(r =>
        {
            var employee = employeesById[r.EmployeeId];
            var explanation = MatchExplanationBuilder.Build(matchProject, candidates[r.EmployeeId], r, id => skillNames[id]);
            var c = r.Components;
            var evidence = employee.Skills
                .Where(s => kinds.ContainsKey(s.SkillId))
                .OrderBy(s => kinds[s.SkillId] == SkillKind.Required ? 0 : 1)
                .ThenBy(s => s.CanonicalName, StringComparer.Ordinal)
                .Select(s => new MatchEvidenceDto(s.SkillId, s.CanonicalName, kinds[s.SkillId], s.Source, s.Evidence))
                .ToList();
            return new MatchResultDto(
                r.EmployeeId,
                employee.DisplayName,
                r.Rank,
                r.Score * 100,
                r.Score * 100,
                null,
                Refs(r.MatchedRequiredSkillIds, skillNames),
                Refs(r.MatchedPreferredSkillIds, skillNames),
                Refs(r.MissingPreferredSkillIds, skillNames),
                c.Experience,
                new ScoreComponentsDto(
                    c.Required, c.Preferred, c.Experience, c.TargetYears, c.TotalYears,
                    new ScoreContributionsDto(c.RequiredContribution * 100, c.PreferredContribution * 100, c.ExperienceContribution * 100)),
                r.TieSize,
                employee.Availability,
                explanation.Text,
                explanation.Limitations,
                evidence);
        }).ToList();
        scoring.Stop();

        var warnings = new List<string>();
        if (matchProject.RequiredSkillIds.Count == 0)
        {
            warnings.Add("This project lists no required skills, so the skill gate admits every active employee who passes the other gates.");
        }

        if (ranking.EligibleCount == 0)
        {
            warnings.Add("No active employee passes all eligibility gates for this project. Near matches are never returned as qualified.");
        }

        total.Stop();
        return ServiceResult.Ok(new MatchResponse(
            strategy,
            MatchStrategy.Baseline,
            ranking.EligibleCount == 0 ? MatchStatus.NoEligibleCandidates : MatchStatus.Ok,
            warnings,
            project.Id,
            project.Name,
            ranking.CandidateCount,
            ranking.EligibleCount,
            ranking.ExcludedCount,
            new GateCountsDto(
                ranking.ExcludedByGate.MissingRequiredSkill,
                ranking.ExcludedByGate.ExperienceUnknown,
                ranking.ExcludedByGate.ExperienceBelowMinimum,
                ranking.ExcludedByGate.AvailabilityNotAvailable),
            new MatchConfigDto(
                ScoringV1.Version,
                EligibilityRules.Version,
                new ScoringWeightsDto(ScoringV1.RequiredWeight, ScoringV1.PreferredWeight, ScoringV1.ExperienceWeight),
                ranking.TargetYears,
                null,
                k,
                null,
                null,
                null),
            new MatchTimingDto(Ms(total), Ms(scoring)),
            results));
    }

    private static ValidationErrors Validate(MatchRequest request)
    {
        var errors = new ValidationErrors();
        if (request.ProjectId is null || request.ProjectId == Guid.Empty)
        {
            errors.Add("projectId", "A project ID is required.");
        }

        if (string.IsNullOrWhiteSpace(request.Strategy))
        {
            errors.Add("strategy", $"Required. One of: {string.Join(", ", MatchStrategy.All)}.");
        }
        else if (!MatchStrategy.All.Contains(request.Strategy))
        {
            errors.Add("strategy", $"Must be one of: {string.Join(", ", MatchStrategy.All)}.");
        }

        if (request.TopK is { } topK && (topK < 1 || topK > MaxTopK))
        {
            errors.Add("topK", $"Must be between 1 and {MaxTopK}.");
        }

        if (request.StructuredWeight is { } w)
        {
            if (request.Strategy is not MatchStrategy.Hybrid and not MatchStrategy.Compare)
            {
                errors.Add("structuredWeight", "Applies only to the hybrid strategy.");
            }
            else if (w < 0 || w > 1)
            {
                errors.Add("structuredWeight", "Must be between 0 and 1.");
            }
        }

        return errors;
    }

    private static List<SkillRefDto> Refs(IEnumerable<Guid> ids, Dictionary<Guid, string> names) =>
        ids.Select(id => new SkillRefDto(id, names[id])).ToList();

    private static decimal Ms(Stopwatch stopwatch) => Math.Round((decimal)stopwatch.Elapsed.TotalMilliseconds, 2);
}
