using System.Diagnostics;
using Microsoft.EntityFrameworkCore;
using Pgvector;
using SkillMatch.Core.Embeddings;
using SkillMatch.Infrastructure.Common;
using SkillMatch.Infrastructure.Evaluation;
using SkillMatch.Infrastructure.Matching;
using SkillMatch.Infrastructure.Persistence;

namespace SkillMatch.Infrastructure.Embeddings;

public static class EmbeddingEntityType
{
    public const string Employee = "employee";
    public const string Project = "project";
}

public sealed record EmbeddingTargets(IReadOnlyCollection<Guid> EmployeeIds, IReadOnlyCollection<Guid> ProjectIds);

/// <summary>Per-entity refresh outcome: <c>ok</c> (generated now), <c>skipped</c> (already current, reused) or <c>failed</c>.</summary>
public sealed record EmbeddingEntityOutcome(string EntityType, Guid EntityId, string Status, string? ErrorCategory);

/// <summary>
/// What one refresh did. <c>Generated</c>/<c>Reused</c>/<c>Failed</c> count vectors; <c>GenerationRequests</c> counts
/// <c>/api/embed</c> calls and <c>IdentityRequests</c> counts model-identity lookups; both are 0 when every vector was current.
/// </summary>
public sealed record EmbeddingRefreshReport(
    int Requested,
    int Generated,
    int Reused,
    int Failed,
    int GenerationRequests,
    int IdentityRequests,
    long? PromptEvalCountTotal,
    string? ProviderFailure,
    decimal ElapsedMs,
    EmbeddingIdentity Identity,
    IReadOnlyList<EmbeddingEntityOutcome> Results);

public sealed record EmbeddingStatusCounts(int Current, int Stale, int Missing, int Invalid);

public sealed record EmbeddingStatusReport(EmbeddingIdentity Identity, EmbeddingStatusCounts Employees, EmbeddingStatusCounts Projects, int HeldOutProjectsExcluded);

/// <summary>Serializes embedding generation in this process (approved 14f). Waiting honours cancellation.</summary>
public sealed class EmbeddingRefreshGate : IDisposable
{
    private readonly SemaphoreSlim _semaphore = new(1, 1);

    public async Task<IDisposable> EnterAsync(CancellationToken cancellationToken)
    {
        await _semaphore.WaitAsync(cancellationToken);
        return new Releaser(_semaphore);
    }

    public void Dispose() => _semaphore.Dispose();

    private sealed class Releaser(SemaphoreSlim semaphore) : IDisposable
    {
        private int _released;

        public void Dispose()
        {
            if (Interlocked.Exchange(ref _released, 1) == 0)
            {
                semaphore.Release();
            }
        }
    }
}

/// <summary>
/// Embedding cache lifecycle (AI_MATCHING_SPEC "Embedding lifecycle"; approved 14f/14h with amendments).
/// <list type="number">
/// <item>Read current sources and stored rows (no transaction) and classify each target as current, stale, missing or invalid.</item>
/// <item>If anything needs work, enter the process-wide gate, re-classify (another request may have refreshed), and call the
/// provider. No database transaction is open during provider calls.</item>
/// <item>Persist in one short transaction: re-read each entity's source, recompute its hash, and upsert only when it still
/// equals the embedded hash (otherwise <c>SourceChanged</c>). A concurrent edit that commits after this check leaves a row
/// whose hash no longer matches, and matching always re-verifies hashes in its own snapshot, so such a row is treated as
/// stale and can never influence a ranking.</item>
/// </list>
/// Held-out project vectors are never generated: project targets are checked against <see cref="HeldOutProjectGuard"/>,
/// and an invalid guard refuses every refresh (fail closed).
/// </summary>
public sealed class EmbeddingService(
    SkillMatchDbContext db,
    IEmbeddingProvider provider,
    EmbeddingRefreshGate gate,
    HeldOutProjectGuard guard,
    TimeProvider time)
{
    public EmbeddingIdentity Identity => provider.Identity;

    /// <summary>Makes the given targets current (lazy refresh for matching). The caller has already applied the guard;
    /// this method re-checks it and throws if a held-out project is targeted.</summary>
    public async Task<EmbeddingRefreshReport> EnsureCurrentAsync(EmbeddingTargets targets, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(targets);
        foreach (var projectId in targets.ProjectIds)
        {
            if (guard.Check(projectId) != HeldOutDecision.Allowed)
            {
                throw new InvalidOperationException("Embedding refresh refused: held-out project or invalid guard configuration.");
            }
        }

        return await RefreshCoreAsync(targets.EmployeeIds.Distinct().ToList(), targets.ProjectIds.Distinct().ToList(), cancellationToken, verifyIdentityWhenCurrent: true);
    }

    /// <summary>
    /// Freeze-gated variant for the SM-06 evaluation runner only (D71, D86). A held-out project target is accepted only
    /// when <paramref name="authorization"/> permits it on the exact connected database; every other project still
    /// needs the ordinary guard's approval, and an invalid guard refuses everything. Not reachable from the API.
    /// </summary>
    internal async Task<EmbeddingRefreshReport> EnsureCurrentAsync(EmbeddingTargets targets, FrozenEvaluationAuthorization authorization, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(targets);
        ArgumentNullException.ThrowIfNull(authorization);
        var database = db.Database.GetDbConnection().Database;
        foreach (var projectId in targets.ProjectIds)
        {
            var decision = guard.Check(projectId);
            if (decision == HeldOutDecision.Allowed || (decision == HeldOutDecision.Locked && authorization.Permits(projectId, database)))
            {
                continue;
            }

            throw new InvalidOperationException("Embedding refresh refused: the project is not covered by the verified evaluation authorization, or the guard configuration is invalid.");
        }

        return await RefreshCoreAsync(targets.EmployeeIds.Distinct().ToList(), targets.ProjectIds.Distinct().ToList(), cancellationToken, verifyIdentityWhenCurrent: true);
    }

    /// <summary>Explicit refresh (API and CLI). Targeted: one employee or project. Bulk: stale/missing vectors of all
    /// non-archived employees and all non-archived, non-held-out projects.</summary>
    public async Task<ServiceResult<EmbeddingRefreshReport>> RefreshAsync(string? entityType, Guid? entityId, CancellationToken cancellationToken)
    {
        if (!guard.IsValid)
        {
            return ServiceResult.Unavailable<EmbeddingRefreshReport>(
                "Embedding refresh is unavailable: the held-out evaluation guard configuration is invalid (fail closed).", MatchErrorCodes.HeldOutGuardUnavailable);
        }

        if (entityId is null && entityType is null)
        {
            var employees = await db.Employees.AsNoTracking().Where(e => e.ArchivedAt == null).Select(e => e.Id).ToListAsync(cancellationToken);
            var projects = (await db.Projects.AsNoTracking().Where(p => p.ArchivedAt == null).Select(p => p.Id).ToListAsync(cancellationToken))
                .Where(id => guard.Check(id) == HeldOutDecision.Allowed).ToList();
            return ServiceResult.Ok(await RefreshCoreAsync(employees, projects, cancellationToken));
        }

        var errors = new Core.Validation.ValidationErrors();
        if (entityType is not (EmbeddingEntityType.Employee or EmbeddingEntityType.Project))
        {
            errors.Add("entityType", "Must be 'employee' or 'project' (or omit both fields for a bulk refresh).");
        }

        if (entityId is null || entityId == Guid.Empty)
        {
            errors.Add("entityId", "Required when entityType is given.");
        }

        if (!errors.IsValid)
        {
            return ServiceResult.Invalid<EmbeddingRefreshReport>(errors);
        }

        var id = entityId!.Value;
        if (entityType == EmbeddingEntityType.Project)
        {
            if (guard.Check(id) == HeldOutDecision.Locked)
            {
                return ServiceResult.Conflict<EmbeddingRefreshReport>(
                    "This is a held-out test project. Its query embedding is not generated before the evaluation freeze.", code: MatchErrorCodes.HeldOutProjectLocked);
            }

            var project = await db.Projects.AsNoTracking().Where(p => p.Id == id).Select(p => new { p.ArchivedAt }).SingleOrDefaultAsync(cancellationToken);
            if (project is null)
            {
                return ServiceResult.NotFound<EmbeddingRefreshReport>("Project not found.");
            }

            return project.ArchivedAt is not null
                ? ServiceResult.Conflict<EmbeddingRefreshReport>("Archived projects are not embedded.", code: MatchErrorCodes.ProjectArchived)
                : ServiceResult.Ok(await RefreshCoreAsync([], [id], cancellationToken));
        }

        var employee = await db.Employees.AsNoTracking().Where(e => e.Id == id).Select(e => new { e.ArchivedAt }).SingleOrDefaultAsync(cancellationToken);
        if (employee is null)
        {
            return ServiceResult.NotFound<EmbeddingRefreshReport>("Employee not found.");
        }

        return employee.ArchivedAt is not null
            ? ServiceResult.Conflict<EmbeddingRefreshReport>("Archived employees are not embedded.", code: "employeeArchived")
            : ServiceResult.Ok(await RefreshCoreAsync([id], [], cancellationToken));
    }

    /// <summary>Counts current/stale/missing/invalid vectors without calling the provider. Held-out projects are excluded.</summary>
    public async Task<EmbeddingStatusReport> StatusAsync(CancellationToken cancellationToken)
    {
        var employeeInputs = await EmbeddingSources.EmployeeInputsAsync(db, null, cancellationToken);
        var allProjects = await EmbeddingSources.ProjectInputsAsync(db, null, cancellationToken);
        var projectInputs = allProjects.Where(p => guard.Check(p.Key) == HeldOutDecision.Allowed).ToDictionary(p => p.Key, p => p.Value);
        var storedEmployees = await EmbeddingSources.StoredEmployeesAsync(db, employeeInputs.Keys, cancellationToken);
        var storedProjects = await EmbeddingSources.StoredProjectsAsync(db, projectInputs.Keys, cancellationToken);
        return new EmbeddingStatusReport(
            Identity,
            Count(employeeInputs, storedEmployees),
            Count(projectInputs, storedProjects),
            allProjects.Count - projectInputs.Count);
    }

    private EmbeddingStatusCounts Count(Dictionary<Guid, CanonicalEmbeddingInput> inputs, Dictionary<Guid, StoredEmbedding> stored)
    {
        var states = inputs.Select(i => EmbeddingCurrency.Check(stored.GetValueOrDefault(i.Key), i.Value, Identity).State).ToList();
        return new EmbeddingStatusCounts(
            states.Count(s => s == EmbeddingState.Current),
            states.Count(s => s == EmbeddingState.Stale),
            states.Count(s => s == EmbeddingState.Missing),
            states.Count(s => s == EmbeddingState.Invalid));
    }

    /// <param name="verifyIdentityWhenCurrent">For matching: when every vector is already current, still perform one
    /// identity lookup and fail every target if the pinned provider identity cannot be verified (conservative policy,
    /// SM-04 review). Explicit refreshes that generate nothing use no vectors and skip it.</param>
    private async Task<EmbeddingRefreshReport> RefreshCoreAsync(List<Guid> employeeIds, List<Guid> projectIds, CancellationToken cancellationToken,
        bool verifyIdentityWhenCurrent = false)
    {
        var clock = Stopwatch.StartNew();
        var requested = employeeIds.Count + projectIds.Count;
        var pending = await ClassifyAsync(employeeIds, projectIds, cancellationToken);
        if (pending.Work.Count == 0)
        {
            return await WarmReportAsync(requested, pending.Current, verifyIdentityWhenCurrent, clock, cancellationToken);
        }

        using (await gate.EnterAsync(cancellationToken))
        {
            // Another request may have refreshed while this one waited.
            pending = await ClassifyAsync(employeeIds, projectIds, cancellationToken);
            if (pending.Work.Count == 0)
            {
                return await WarmReportAsync(requested, pending.Current, verifyIdentityWhenCurrent, clock, cancellationToken);
            }

            var items = pending.Work.Select(w => new EmbeddingItem(Key(w.Type, w.Id), w.Input.Text)).ToList();
            var outcome = await provider.EmbedAsync(items, cancellationToken);
            var byKey = outcome.Items.ToDictionary(i => i.Key, StringComparer.Ordinal);
            var generated = pending.Work.Where(w => byKey[Key(w.Type, w.Id)].Vector is not null).ToList();
            var written = await PersistAsync(generated, byKey, cancellationToken);

            var results = pending.Work.Select(w =>
            {
                var r = byKey[Key(w.Type, w.Id)];
                return r.Vector is null ? new EmbeddingEntityOutcome(w.Type, w.Id, "failed", r.Failure)
                    : written.Contains(Key(w.Type, w.Id)) ? new EmbeddingEntityOutcome(w.Type, w.Id, "ok", null)
                    : new EmbeddingEntityOutcome(w.Type, w.Id, "failed", EmbeddingFailures.SourceChanged);
            }).ToList();
            return Report(requested, pending.Current, results, outcome.ProviderFailure, outcome.GenerationRequests, outcome.IdentityRequests, outcome.PromptEvalCountTotal, clock);
        }
    }

    private async Task<EmbeddingRefreshReport> WarmReportAsync(int requested, List<EmbeddingEntityOutcome> current, bool verifyIdentity,
        Stopwatch clock, CancellationToken cancellationToken)
    {
        if (!verifyIdentity)
        {
            return Report(requested, current, [], null, 0, 0, null, clock);
        }

        var failure = await provider.VerifyIdentityAsync(cancellationToken);
        if (failure is null)
        {
            return Report(requested, current, [], null, 0, 1, null, clock);
        }

        // Cached vectors are not trusted when the pinned model identity cannot be verified.
        var failed = current.Select(c => c.Status == "skipped" ? c with { Status = "failed", ErrorCategory = failure } : c).ToList();
        return Report(requested, failed, [], failure, 0, 1, null, clock);
    }

    private sealed record WorkItem(string Type, Guid Id, CanonicalEmbeddingInput Input);

    private sealed record Classification(List<WorkItem> Work, List<EmbeddingEntityOutcome> Current);

    private async Task<Classification> ClassifyAsync(List<Guid> employeeIds, List<Guid> projectIds, CancellationToken cancellationToken)
    {
        var work = new List<WorkItem>();
        var current = new List<EmbeddingEntityOutcome>();
        if (employeeIds.Count > 0)
        {
            var inputs = await EmbeddingSources.EmployeeInputsAsync(db, employeeIds, cancellationToken);
            var stored = await EmbeddingSources.StoredEmployeesAsync(db, employeeIds, cancellationToken);
            Classify(EmbeddingEntityType.Employee, employeeIds, inputs, stored, work, current);
        }

        if (projectIds.Count > 0)
        {
            var inputs = await EmbeddingSources.ProjectInputsAsync(db, projectIds, cancellationToken);
            var stored = await EmbeddingSources.StoredProjectsAsync(db, projectIds, cancellationToken);
            Classify(EmbeddingEntityType.Project, projectIds, inputs, stored, work, current);
        }

        return new Classification(work, current);
    }

    private void Classify(string type, List<Guid> ids, Dictionary<Guid, CanonicalEmbeddingInput> inputs, Dictionary<Guid, StoredEmbedding> stored,
        List<WorkItem> work, List<EmbeddingEntityOutcome> current)
    {
        foreach (var id in ids)
        {
            if (!inputs.TryGetValue(id, out var input))
            {
                current.Add(new EmbeddingEntityOutcome(type, id, "failed", "NotFoundOrArchived"));
                continue;
            }

            if (EmbeddingCurrency.Check(stored.GetValueOrDefault(id), input, Identity).IsUsable)
            {
                current.Add(new EmbeddingEntityOutcome(type, id, "skipped", null));
            }
            else
            {
                work.Add(new WorkItem(type, id, input));
            }
        }
    }

    private async Task<HashSet<string>> PersistAsync(List<WorkItem> generated, Dictionary<string, EmbeddingItemResult> byKey, CancellationToken cancellationToken)
    {
        var written = new HashSet<string>(StringComparer.Ordinal);
        if (generated.Count == 0)
        {
            return written;
        }

        var identity = Identity;
        var now = time.GetUtcNow();
        await using var tx = await db.Database.BeginTransactionAsync(cancellationToken);
        var employeeIds = generated.Where(g => g.Type == EmbeddingEntityType.Employee).Select(g => g.Id).ToList();
        var projectIds = generated.Where(g => g.Type == EmbeddingEntityType.Project).Select(g => g.Id).ToList();
        var employees = employeeIds.Count > 0 ? await EmbeddingSources.EmployeeInputsAsync(db, employeeIds, cancellationToken) : [];
        var projects = projectIds.Count > 0 ? await EmbeddingSources.ProjectInputsAsync(db, projectIds, cancellationToken) : [];

        foreach (var w in generated)
        {
            var currentInput = w.Type == EmbeddingEntityType.Employee ? employees.GetValueOrDefault(w.Id) : projects.GetValueOrDefault(w.Id);
            if (currentInput is null || !string.Equals(currentInput.InputHash, w.Input.InputHash, StringComparison.Ordinal))
            {
                continue; // source changed (or archived) while the provider was working
            }

            var r = byKey[Key(w.Type, w.Id)];
            var vector = new Vector(r.Vector!);
            if (w.Type == EmbeddingEntityType.Employee)
            {
                await db.Database.ExecuteSqlAsync($"""
                    INSERT INTO employee_embeddings (employee_id, embedding, model_id, model_digest, template_version, prompt_role, dimensions, input_hash, prompt_eval_count, created_at)
                    VALUES ({w.Id}, {vector}, {identity.ModelId}, {identity.ModelDigest}, {identity.TemplateVersion}, {w.Input.Role}, {identity.Dimensions}, {w.Input.InputHash}, {r.PromptEvalCount}, {now})
                    ON CONFLICT (employee_id) DO UPDATE SET embedding = EXCLUDED.embedding, model_id = EXCLUDED.model_id, model_digest = EXCLUDED.model_digest,
                        template_version = EXCLUDED.template_version, prompt_role = EXCLUDED.prompt_role, dimensions = EXCLUDED.dimensions,
                        input_hash = EXCLUDED.input_hash, prompt_eval_count = EXCLUDED.prompt_eval_count, created_at = EXCLUDED.created_at
                    """, cancellationToken);
            }
            else
            {
                await db.Database.ExecuteSqlAsync($"""
                    INSERT INTO project_embeddings (project_id, embedding, model_id, model_digest, template_version, prompt_role, dimensions, input_hash, prompt_eval_count, created_at)
                    VALUES ({w.Id}, {vector}, {identity.ModelId}, {identity.ModelDigest}, {identity.TemplateVersion}, {w.Input.Role}, {identity.Dimensions}, {w.Input.InputHash}, {r.PromptEvalCount}, {now})
                    ON CONFLICT (project_id) DO UPDATE SET embedding = EXCLUDED.embedding, model_id = EXCLUDED.model_id, model_digest = EXCLUDED.model_digest,
                        template_version = EXCLUDED.template_version, prompt_role = EXCLUDED.prompt_role, dimensions = EXCLUDED.dimensions,
                        input_hash = EXCLUDED.input_hash, prompt_eval_count = EXCLUDED.prompt_eval_count, created_at = EXCLUDED.created_at
                    """, cancellationToken);
            }

            written.Add(Key(w.Type, w.Id));
        }

        await tx.CommitAsync(cancellationToken);
        return written;
    }

    private EmbeddingRefreshReport Report(int requested, List<EmbeddingEntityOutcome> current, List<EmbeddingEntityOutcome> worked, string? providerFailure,
        int generationRequests, int identityRequests, long? promptEvalCount, Stopwatch clock)
    {
        var all = current.Concat(worked).ToList();
        return new EmbeddingRefreshReport(
            requested,
            all.Count(r => r.Status == "ok"),
            all.Count(r => r.Status == "skipped"),
            all.Count(r => r.Status == "failed"),
            generationRequests,
            identityRequests,
            promptEvalCount,
            providerFailure,
            Math.Round((decimal)clock.Elapsed.TotalMilliseconds, 2),
            Identity,
            all);
    }

    private static string Key(string type, Guid id) => type + ":" + id.ToString("D");
}
