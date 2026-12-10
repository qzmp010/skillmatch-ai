using System.Data;
using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Pgvector;
using Pgvector.EntityFrameworkCore;
using SkillMatch.Core.Domain;
using SkillMatch.Core.Embeddings;
using SkillMatch.Core.Matching;
using SkillMatch.Core.Validation;
using SkillMatch.Infrastructure.Common;
using SkillMatch.Infrastructure.Embeddings;
using SkillMatch.Infrastructure.Evaluation;
using SkillMatch.Infrastructure.Health;
using SkillMatch.Infrastructure.Persistence;

namespace SkillMatch.Infrastructure.Matching;

/// <summary>Everything computed for one project from one consistent snapshot (reusable by the SM-06 runner).</summary>
public sealed class MatchComputation
{
    internal MatchComputation(MatchSnapshot snapshot, BaselineRanking baseline)
    {
        Snapshot = snapshot;
        Baseline = baseline;
    }

    internal MatchSnapshot Snapshot { get; }

    public BaselineRanking Baseline { get; }

    /// <summary>Semantic ranking of the complete eligible pool, or null when it could not be completed.</summary>
    public IReadOnlyList<SemanticResult>? Semantic { get; internal set; }

    /// <summary>Hybrid ranking of the complete eligible pool, or null when it could not be completed. Never partial.</summary>
    public IReadOnlyList<HybridResult>? Hybrid { get; internal set; }

    /// <summary>True when semantic and hybrid rankings are complete. Formal evaluation must fail when this is false.</summary>
    public bool SemanticComplete => Semantic is not null && Hybrid is not null;

    public List<EmbeddingFailureDto> Failures { get; } = [];

    public EmbeddingRefreshReport? Refresh { get; internal set; }

    public bool SnapshotRetried { get; internal set; }

    public decimal EmbeddingMs { get; internal set; }

    public decimal RetrievalMs { get; internal set; }

    public decimal ScoringMs { get; internal set; }
}

/// <summary>Data loaded inside the snapshot transaction.</summary>
internal sealed record MatchSnapshot(
    Guid ProjectId,
    string ProjectName,
    string ProjectDescription,
    MatchProject MatchProject,
    Dictionary<Guid, string> SkillNames,
    Dictionary<Guid, string> SkillKinds,
    Dictionary<Guid, SnapshotEmployee> Employees);

internal sealed record SnapshotEmployee(
    Guid Id,
    string DisplayName,
    string Title,
    string Summary,
    string ExperienceText,
    decimal? TotalYears,
    string Availability,
    List<SnapshotSkill> Skills);

internal sealed record SnapshotSkill(Guid SkillId, string CanonicalName, string Source, string? Evidence);

/// <summary>
/// Interactive matching (baseline, semantic diagnostic, hybrid, compare). Lifecycle (SM-04 amendment 1):
/// <list type="number">
/// <item>Validate the request and apply the held-out guard before reading anything.</item>
/// <item>Pre-read sources and compute eligibility-v1 to find the project and eligible employees that need vectors.</item>
/// <item>Refresh missing or stale vectors without holding a transaction (<see cref="EmbeddingService"/>).</item>
/// <item>Open a fresh short REPEATABLE READ snapshot: recompute eligibility, re-verify every input hash, vector identity and
/// vector validity, run baseline scoring and the exact SQL cosine query against that same snapshot.</item>
/// <item>Rank the complete eligible pool, then apply top K.</item>
/// </list>
/// If the snapshot finds vectors invalidated by concurrent edits, it is released and at most one more refresh and snapshot
/// are attempted. Then hybrid falls back to baseline, semantic is unavailable, and compare marks those columns unavailable.
/// Baseline requests never touch the embedding service or provider.
/// </summary>
public sealed class MatchingService(
    SkillMatchDbContext db,
    HeldOutProjectGuard guard,
    EmbeddingService embeddings,
    EmbeddingVerifier verifier)
{
    public const int DefaultTopK = 5;
    public const int MaxTopK = 20;

    public MatchOptionsDto GetOptions()
    {
        var identity = embeddings.Identity;
        var verification = verifier.Current; // cached; never triggers an Ollama call
        return new MatchOptionsDto(
            ScoringV1.Version,
            EligibilityRules.Version,
            DefaultTopK,
            MaxTopK,
            MatchStrategy.All.Select(s => new StrategyOptionDto(s, true, s == MatchStrategy.Baseline ? null : "Requires local Ollama embeddings; falls back or reports unavailable if they cannot be completed.")).ToList(),
            new HeldOutGuardDto(true, guard.IsValid ? "valid" : "invalid", guard.Error, guard.LockedProjectIds),
            new EmbeddingOptionsDto(identity.ModelId, identity.ModelDigest, identity.TemplateVersion, identity.Dimensions,
                SemanticHybridScorer.StructuredWeight, verification.Status, verification.VerifiedAt));
    }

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

        var project = await db.Projects.AsNoTracking().Where(p => p.Id == projectId).Select(p => new { p.ArchivedAt }).SingleOrDefaultAsync(cancellationToken);
        if (project is null)
        {
            return ServiceResult.NotFound<MatchResponse>("Project not found.");
        }

        if (project.ArchivedAt is not null)
        {
            return ServiceResult.Conflict<MatchResponse>("Archived projects cannot be matched.", code: MatchErrorCodes.ProjectArchived);
        }

        var computation = await ComputeAsync(projectId, includeSemantic: strategy != MatchStrategy.Baseline, cancellationToken);
        if (computation is null)
        {
            return ServiceResult.NotFound<MatchResponse>("Project not found.");
        }

        var k = request.TopK ?? DefaultTopK;
        if (strategy == MatchStrategy.Semantic && computation.Baseline.EligibleCount > 0 && !computation.SemanticComplete)
        {
            return ServiceResult.Unavailable<MatchResponse>(
                $"Semantic matching is unavailable: {computation.Failures.Count} embedding(s) could not be completed ({FailureSummary(computation)}). Baseline matching remains available.",
                MatchErrorCodes.SemanticUnavailable);
        }

        total.Stop();
        return ServiceResult.Ok(BuildResponse(strategy, k, computation, total));
    }

    /// <summary>
    /// Computes baseline and, when requested, semantic and hybrid rankings for one project from one consistent snapshot.
    /// Never substitutes baseline for semantic/hybrid: when vectors cannot be completed, <see cref="MatchComputation.Semantic"/>
    /// and <see cref="MatchComputation.Hybrid"/> are null and <see cref="MatchComputation.Failures"/> says why. HTTP callers
    /// apply the interactive fallback; the formal evaluation runner must fail instead. This method itself refuses held-out
    /// projects and an invalid guard (also for baseline-only computation); <see cref="EmbeddingService"/> re-checks before
    /// any project vector is generated. Held-out projects can only be ranked through the freeze-gated overload (D86).
    /// </summary>
    public Task<MatchComputation?> ComputeAsync(Guid projectId, bool includeSemantic, CancellationToken cancellationToken)
    {
        if (guard.Check(projectId) != HeldOutDecision.Allowed)
        {
            throw new InvalidOperationException(
                "Ranking refused: held-out project or invalid guard configuration. Held-out projects are ranked only by the freeze-gated evaluation runner.");
        }

        return ComputeCoreAsync(projectId, includeSemantic, null, cancellationToken);
    }

    /// <summary>
    /// Freeze-gated computation for the SM-06 evaluation runner only (D71, D86). A held-out project is accepted only when
    /// <paramref name="authorization"/> permits it on the exact connected database; the same production snapshot,
    /// scoring and ranking code runs. Not reachable from the API, configuration or the ordinary CLI commands.
    /// </summary>
    internal Task<MatchComputation?> ComputeAsync(Guid projectId, bool includeSemantic, FrozenEvaluationAuthorization authorization, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(authorization);
        var decision = guard.Check(projectId);
        var permitted = decision == HeldOutDecision.Allowed
            || (decision == HeldOutDecision.Locked && authorization.Permits(projectId, db.Database.GetDbConnection().Database));
        if (!permitted)
        {
            throw new InvalidOperationException("Ranking refused: the project is not covered by the verified evaluation authorization, or the guard configuration is invalid.");
        }

        return ComputeCoreAsync(projectId, includeSemantic, authorization, cancellationToken);
    }

    private async Task<MatchComputation?> ComputeCoreAsync(Guid projectId, bool includeSemantic, FrozenEvaluationAuthorization? authorization, CancellationToken cancellationToken)
    {
        MatchComputation? result = null;
        decimal embeddingMs = 0;
        for (var attempt = 0; attempt < 2; attempt++)
        {
            EmbeddingRefreshReport? refresh = null;
            if (includeSemantic)
            {
                var clock = Stopwatch.StartNew();
                var pre = await LoadSnapshotAsync(projectId, cancellationToken);
                if (pre is null)
                {
                    return null;
                }

                var preRanking = Rank(pre);
                if (preRanking.EligibleCount > 0)
                {
                    var targets = new EmbeddingTargets(preRanking.Results.Select(r => r.EmployeeId).ToList(), [projectId]);
                    refresh = authorization is null
                        ? await embeddings.EnsureCurrentAsync(targets, cancellationToken)
                        : await embeddings.EnsureCurrentAsync(targets, authorization, cancellationToken);
                }

                embeddingMs += Ms(clock);
            }

            result = await SnapshotAsync(projectId, includeSemantic, cancellationToken);
            if (result is null)
            {
                return null;
            }

            result.Refresh = refresh;
            result.EmbeddingMs = embeddingMs;
            result.SnapshotRetried = attempt > 0;
            var refreshFailed = refresh?.Results.Where(r => r.Status == "failed").ToList() ?? [];
            foreach (var failure in refreshFailed)
            {
                // Prefer the provider's category over the snapshot's "missing" for the same entity.
                result.Failures.RemoveAll(f => f.EntityId == failure.EntityId && f.EntityType == failure.EntityType);
                result.Failures.Add(new EmbeddingFailureDto(failure.EntityType, failure.EntityId, failure.ErrorCategory ?? "Unknown"));
            }

            if (result.Failures.Count > 0)
            {
                // Any refresh or identity failure (even for vectors the snapshot found current) makes the semantic side unavailable.
                result.Semantic = null;
                result.Hybrid = null;
            }

            var sourceChangedOnly = result.Failures.Count > 0 && refreshFailed.All(f => f.ErrorCategory == EmbeddingFailures.SourceChanged);
            if (!includeSemantic || result.SemanticComplete || result.Baseline.EligibleCount == 0 || !sourceChangedOnly || attempt == 1)
            {
                break;
            }
        }

        return result;
    }

    private async Task<MatchComputation?> SnapshotAsync(Guid projectId, bool includeSemantic, CancellationToken cancellationToken)
    {
        await using var tx = await db.Database.BeginTransactionAsync(IsolationLevel.RepeatableRead, cancellationToken);
        var snapshot = await LoadSnapshotAsync(projectId, cancellationToken);
        if (snapshot is null)
        {
            return null;
        }

        var scoringClock = Stopwatch.StartNew();
        var ranking = Rank(snapshot);
        var computation = new MatchComputation(snapshot, ranking) { ScoringMs = Ms(scoringClock) };
        if (!includeSemantic || ranking.EligibleCount == 0)
        {
            await tx.CommitAsync(cancellationToken);
            return computation;
        }

        var retrieval = Stopwatch.StartNew();
        var identity = embeddings.Identity;
        var eligibleIds = ranking.Results.Select(r => r.EmployeeId).ToList();
        var projectInput = CanonicalText.ForProject(new ProjectEmbeddingSource(
            snapshot.ProjectDescription,
            snapshot.MatchProject.RequiredSkillIds.Select(id => snapshot.SkillNames[id]).ToList(),
            snapshot.MatchProject.PreferredSkillIds.Select(id => snapshot.SkillNames[id]).ToList()));
        var storedProject = (await EmbeddingSources.StoredProjectsAsync(db, [projectId], cancellationToken)).GetValueOrDefault(projectId);
        var projectCheck = EmbeddingCurrency.Check(storedProject, projectInput, identity);
        if (!projectCheck.IsUsable)
        {
            computation.Failures.Add(new EmbeddingFailureDto(EmbeddingEntityType.Project, projectId, CheckCategory(projectCheck)));
        }

        var stored = await EmbeddingSources.StoredEmployeesAsync(db, eligibleIds, cancellationToken);
        foreach (var id in eligibleIds)
        {
            var e = snapshot.Employees[id];
            var input = CanonicalText.ForEmployee(new EmployeeEmbeddingSource(e.Title, e.Summary, e.ExperienceText, e.Skills.Select(s => s.CanonicalName).ToList()));
            var check = EmbeddingCurrency.Check(stored.GetValueOrDefault(id), input, identity);
            if (!check.IsUsable)
            {
                computation.Failures.Add(new EmbeddingFailureDto(EmbeddingEntityType.Employee, id, CheckCategory(check)));
            }
        }

        if (computation.Failures.Count == 0)
        {
            var query = new Vector(storedProject!.Vector);
            var distances = await db.EmployeeEmbeddings.AsNoTracking()
                .Where(e => eligibleIds.Contains(e.EmployeeId))
                .Select(e => new { e.EmployeeId, Distance = e.Embedding.CosineDistance(query) })
                .ToDictionaryAsync(x => x.EmployeeId, x => x.Distance, cancellationToken);
            foreach (var id in eligibleIds.Where(id => !distances.TryGetValue(id, out var d) || !double.IsFinite(d)))
            {
                computation.Failures.Add(new EmbeddingFailureDto(EmbeddingEntityType.Employee, id, "NonFiniteDistance"));
            }

            computation.RetrievalMs = Ms(retrieval);
            if (computation.Failures.Count == 0)
            {
                var hybridClock = Stopwatch.StartNew();
                computation.Semantic = SemanticHybridScorer.RankSemantic(eligibleIds, distances);
                computation.Hybrid = SemanticHybridScorer.RankHybrid(ranking, computation.Semantic);
                computation.ScoringMs += Ms(hybridClock);
            }
        }
        else
        {
            computation.RetrievalMs = Ms(retrieval);
        }

        await tx.CommitAsync(cancellationToken);
        return computation;
    }

    private async Task<MatchSnapshot?> LoadSnapshotAsync(Guid projectId, CancellationToken cancellationToken)
    {
        var project = await db.Projects.AsNoTracking()
            .Where(p => p.Id == projectId && p.ArchivedAt == null)
            .Select(p => new
            {
                p.Id, p.Name, p.Description, p.MinimumYears, p.AvailabilityRequired,
                Skills = p.Skills.Select(s => new { s.SkillId, s.Kind, s.Skill!.CanonicalName }).ToList(),
            })
            .SingleOrDefaultAsync(cancellationToken);
        if (project is null)
        {
            return null;
        }

        var employees = await db.Employees.AsNoTracking()
            .Where(e => e.ArchivedAt == null)
            .Select(e => new SnapshotEmployee(
                e.Id, e.DisplayName, e.Title, e.Summary, e.ExperienceText, e.TotalYears, e.Availability,
                e.Skills.Select(s => new SnapshotSkill(s.SkillId, s.Skill!.CanonicalName, s.Source, s.Evidence)).ToList()))
            .ToListAsync(cancellationToken);

        var matchProject = new MatchProject(
            project.Id,
            project.Skills.Where(s => s.Kind == SkillKind.Required).Select(s => s.SkillId).ToList(),
            project.Skills.Where(s => s.Kind == SkillKind.Preferred).Select(s => s.SkillId).ToList(),
            project.MinimumYears,
            project.AvailabilityRequired);
        return new MatchSnapshot(
            project.Id,
            project.Name,
            project.Description,
            matchProject,
            project.Skills.ToDictionary(s => s.SkillId, s => s.CanonicalName),
            project.Skills.ToDictionary(s => s.SkillId, s => s.Kind),
            employees.ToDictionary(e => e.Id));
    }

    private static BaselineRanking Rank(MatchSnapshot snapshot) =>
        BaselineScorer.Rank(snapshot.MatchProject, snapshot.Employees.Values.Select(Candidate).ToList());

    private static EligibilityCandidate Candidate(SnapshotEmployee e) =>
        new(e.Id, e.Skills.Select(s => s.SkillId).ToHashSet(), e.TotalYears, e.Availability, Archived: false);

    private MatchResponse BuildResponse(string strategy, int k, MatchComputation c, Stopwatch total)
    {
        var s = c.Snapshot;
        var ranking = c.Baseline;
        var noEligible = ranking.EligibleCount == 0;
        var semanticRequested = strategy != MatchStrategy.Baseline;
        var baselineRanks = ranking.Results.ToDictionary(r => r.EmployeeId, r => r.Rank);
        var semanticRanks = c.Semantic?.ToDictionary(r => r.EmployeeId, r => r.Rank);
        var hybridRanks = c.Hybrid?.ToDictionary(r => r.EmployeeId, r => r.Rank);
        var semanticById = c.Semantic?.ToDictionary(r => r.EmployeeId);
        var hybridById = c.Hybrid?.ToDictionary(r => r.EmployeeId);
        var baselineById = ranking.Results.ToDictionary(r => r.EmployeeId);

        FullPoolRanksDto Ranks(Guid id) => new(baselineRanks[id], semanticRanks?[id], hybridRanks?[id], ranking.EligibleCount);

        List<MatchResultDto> BaselineList() => ranking.Results.Take(k)
            .Select(r => Map(s, r, null, null, r.Rank, r.Score * 100, r.TieSize, Ranks(r.EmployeeId))).ToList();

        List<MatchResultDto> SemanticList() => c.Semantic!.Take(k)
            .Select(r => Map(s, baselineById[r.EmployeeId], r, null, r.Rank, (decimal)(r.Score * 100), r.TieSize, Ranks(r.EmployeeId))).ToList();

        List<MatchResultDto> HybridList() => c.Hybrid!.Take(k)
            .Select(r => Map(s, r.Baseline, semanticById![r.EmployeeId], r, r.Rank, r.Score * 100, r.TieSize, Ranks(r.EmployeeId))).ToList();

        var warnings = new List<string>();
        if (s.MatchProject.RequiredSkillIds.Count == 0)
        {
            warnings.Add("This project lists no required skills, so the skill gate admits every active employee who passes the other gates.");
        }

        if (noEligible)
        {
            warnings.Add("No active employee passes all eligibility gates for this project. Near matches are never returned as qualified.");
        }

        var failureWarning = c.Failures.Count == 0 ? null
            : $"{c.Failures.Count} embedding(s) could not be completed ({FailureSummary(c)}).";

        string effective;
        string status;
        List<MatchResultDto> results;
        CompareColumnsDto? columns = null;
        switch (strategy)
        {
            case MatchStrategy.Baseline:
                effective = MatchStrategy.Baseline;
                status = noEligible ? MatchStatus.NoEligibleCandidates : MatchStatus.Ok;
                results = BaselineList();
                break;
            case MatchStrategy.Semantic:
                effective = MatchStrategy.Semantic;
                status = noEligible ? MatchStatus.NoEligibleCandidates : MatchStatus.Ok;
                results = noEligible ? [] : SemanticList();
                break;
            case MatchStrategy.Hybrid when noEligible || c.SemanticComplete:
                effective = MatchStrategy.Hybrid;
                status = noEligible ? MatchStatus.NoEligibleCandidates : MatchStatus.Ok;
                results = noEligible ? [] : HybridList();
                break;
            case MatchStrategy.Hybrid:
                effective = MatchStrategy.Baseline;
                status = MatchStatus.Fallback;
                warnings.Add($"Hybrid matching is unavailable: {failureWarning} These results are the structured baseline, not hybrid results.");
                results = BaselineList();
                break;
            default: // compare
                effective = MatchStrategy.Compare;
                results = [];
                var aiStatus = noEligible ? MatchStatus.NoEligibleCandidates : c.SemanticComplete ? MatchStatus.Ok : MatchStatus.Unavailable;
                var aiWarnings = aiStatus == MatchStatus.Unavailable ? new List<string> { $"Unavailable: {failureWarning} No semantic or hybrid ranking is shown." } : [];
                status = noEligible ? MatchStatus.NoEligibleCandidates : c.SemanticComplete ? MatchStatus.Ok : MatchStatus.SemanticUnavailable;
                columns = new CompareColumnsDto(
                    new StrategyColumnDto(MatchStrategy.Baseline, noEligible ? MatchStatus.NoEligibleCandidates : MatchStatus.Ok, [], BaselineList()),
                    new StrategyColumnDto(MatchStrategy.Hybrid, aiStatus, aiWarnings, aiStatus == MatchStatus.Ok ? HybridList() : []),
                    new StrategyColumnDto(MatchStrategy.Semantic, aiStatus, aiWarnings, aiStatus == MatchStatus.Ok ? SemanticList() : []));
                break;
        }

        var identity = embeddings.Identity;
        var refresh = c.Refresh;
        EmbeddingRunDto? embeddingRun = semanticRequested
            ? new EmbeddingRunDto(
                identity.ModelId, identity.ModelDigest, identity.TemplateVersion, identity.Dimensions,
                refresh?.Generated ?? 0, refresh?.Reused ?? 0, c.Failures.Count,
                refresh?.GenerationRequests ?? 0, refresh?.IdentityRequests ?? 0, refresh?.PromptEvalCountTotal,
                c.SnapshotRetried, c.Failures,
                noEligible ? "No eligible candidates: no embeddings were needed and the provider was not called." : null)
            : null;

        var structuredWeight = strategy is MatchStrategy.Hybrid or MatchStrategy.Compare ? SemanticHybridScorer.StructuredWeight : (decimal?)null;
        return new MatchResponse(
            strategy,
            effective,
            status,
            warnings,
            s.ProjectId,
            s.ProjectName,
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
                structuredWeight,
                k,
                semanticRequested ? identity.ModelId : null,
                semanticRequested ? identity.ModelDigest : null,
                semanticRequested ? identity.TemplateVersion : null),
            new MatchTimingDto(Ms(total), c.ScoringMs, semanticRequested ? c.EmbeddingMs : null, semanticRequested ? c.RetrievalMs : null),
            results,
            embeddingRun,
            columns);
    }

    private static MatchResultDto Map(
        MatchSnapshot s, BaselineResult b, SemanticResult? semantic, HybridResult? hybrid, int rank, decimal score, int tieSize, FullPoolRanksDto ranks)
    {
        var employee = s.Employees[b.EmployeeId];
        var candidate = Candidate(employee);
        var explanation = MatchExplanationBuilder.Build(s.MatchProject, candidate, b with { TieSize = tieSize }, id => s.SkillNames[id]);
        var text = explanation.Text;
        var limitations = explanation.Limitations.ToList();
        if (semantic is not null)
        {
            text += " " + MatchExplanationBuilder.SemanticSentence(semantic, hybrid);
            limitations.Add(MatchExplanationBuilder.SemanticLimitation);
            if (hybrid is not null)
            {
                limitations.Add(MatchExplanationBuilder.EffectiveWeightsLimitation);
            }
        }

        var c = b.Components;
        var evidence = employee.Skills
            .Where(sk => s.SkillKinds.ContainsKey(sk.SkillId))
            .OrderBy(sk => s.SkillKinds[sk.SkillId] == SkillKind.Required ? 0 : 1)
            .ThenBy(sk => sk.CanonicalName, StringComparer.Ordinal)
            .Select(sk => new MatchEvidenceDto(sk.SkillId, sk.CanonicalName, s.SkillKinds[sk.SkillId], sk.Source, sk.Evidence))
            .ToList();
        return new MatchResultDto(
            b.EmployeeId,
            employee.DisplayName,
            rank,
            score,
            b.Score * 100,
            semantic is null ? null : semantic.Score * 100,
            Refs(b.MatchedRequiredSkillIds, s.SkillNames),
            Refs(b.MatchedPreferredSkillIds, s.SkillNames),
            Refs(b.MissingPreferredSkillIds, s.SkillNames),
            c.Experience,
            new ScoreComponentsDto(
                c.Required, c.Preferred, c.Experience, c.TargetYears, c.TotalYears,
                new ScoreContributionsDto(c.RequiredContribution * 100, c.PreferredContribution * 100, c.ExperienceContribution * 100)),
            tieSize,
            employee.Availability,
            text,
            limitations,
            evidence,
            semantic is null ? null : new SemanticDetailDto(semantic.CosineDistance, semantic.CosineSimilarity, semantic.Score, semantic.Score * 100),
            hybrid is null ? null : new HybridDetailDto(
                SemanticHybridScorer.StructuredWeight, SemanticHybridScorer.SemanticWeight,
                hybrid.StructuredContribution * 100, hybrid.SemanticContribution * 100, hybrid.Score * 100),
            ranks);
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

        if (request.StructuredWeight is not null)
        {
            errors.Add("structuredWeight", "Not supported: the hybrid structured weight is frozen at 0.60 (D17).");
        }

        return errors;
    }

    private static string CheckCategory(EmbeddingCheck check) => check.State switch
    {
        EmbeddingState.Missing => "Missing",
        EmbeddingState.Stale => "Stale:" + check.Reason,
        _ => check.Reason ?? "Invalid",
    };

    private static string FailureSummary(MatchComputation c) =>
        string.Join(", ", c.Failures.GroupBy(f => f.Category).OrderBy(g => g.Key, StringComparer.Ordinal).Select(g => $"{g.Key}: {g.Count()}"));

    private static List<SkillRefDto> Refs(IEnumerable<Guid> ids, Dictionary<Guid, string> names) =>
        ids.Select(id => new SkillRefDto(id, names[id])).ToList();

    private static decimal Ms(Stopwatch stopwatch) => Math.Round((decimal)stopwatch.Elapsed.TotalMilliseconds, 2);
}
