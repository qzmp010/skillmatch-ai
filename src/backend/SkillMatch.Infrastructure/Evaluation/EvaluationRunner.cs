using System.Diagnostics;
using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using SkillMatch.Core.Evaluation;
using SkillMatch.Core.Matching;
using SkillMatch.Infrastructure.Embeddings;
using SkillMatch.Infrastructure.Matching;
using SkillMatch.Infrastructure.Persistence;

namespace SkillMatch.Infrastructure.Evaluation;

public sealed record EvaluationRunRequest(
    string Split,
    string Kind,
    EvaluationInputs Inputs,
    EvaluationDatabaseTarget Target,
    FrozenEvaluationAuthorization? Authorization,
    RunIdentity Identity,
    FreezeEnvironment Environment,
    string RunId,
    int WarmRepetitions = EvaluationProtocol.WarmRepetitions);

public sealed record EvaluationRunResult(EvaluationSummary Summary, string? RankingsCsv, string? MetricsCsv, string? LatencyCsv, IReadOnlyList<string> Log);

/// <summary>
/// SM-06 evaluation runner (ARCHITECTURE IEvaluationRunner; D86–D89). Reuses the production
/// <see cref="MatchingService"/> snapshot, eligibility, baseline, semantic and hybrid code unchanged; computes
/// <c>metrics-v1</c>. Held-out projects require a <see cref="FrozenEvaluationAuthorization"/>; development projects use the
/// ordinary guarded path. Any embedding failure, incomplete semantic side, pool inconsistency, unjudged eligible
/// candidate or non-identical repetition fails the run: baseline is never substituted for semantic or hybrid.
/// </summary>
public sealed class EvaluationRunner(SkillMatchDbContext db, MatchingService matching, IEmbeddingProvider provider, TimeProvider time)
{
    private static readonly string[] Strategies = ["baseline", "semantic", "hybrid"];

    public async Task<EvaluationRunResult> RunAsync(EvaluationRunRequest request, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(request);
        var started = time.GetUtcNow();
        var log = new List<string>();
        var failures = new List<string>();
        var inputs = request.Inputs;
        var heldOut = inputs.TestProjectIds;
        var isTest = request.Split == EvaluationProtocol.TestSplit;
        var auth = request.Authorization;

        void Fail(string message)
        {
            failures.Add(message);
            log.Add("FAILURE: " + message);
        }

        // Request consistency: held-out runs need a matching authorization; development runs must not carry one.
        if (isTest)
        {
            if (auth is null || auth.Kind != request.Kind || !auth.ProjectIds.ToHashSet().SetEquals(heldOut) || auth.Database != request.Target.Database)
            {
                throw new EvaluationSafetyException("A held-out run requires a verified authorization bound to this kind, the frozen test projects and the evaluation database.");
            }
        }
        else if (request.Split != EvaluationProtocol.DevSplit || auth is not null || request.Kind != EvaluationProtocol.KindDevelopment)
        {
            throw new EvaluationSafetyException("Development runs use the dev split, kind 'development' and no held-out authorization.");
        }

        await EvaluationDatabaseGuard.VerifyConnectedAsync(db, request.Target, cancellationToken);
        var strict = await new StrictDatasetVerifier(db).VerifyAsync(inputs.Dataset, heldOut, request.Target == EvaluationDatabaseTarget.Production, cancellationToken);
        foreach (var problem in strict.Problems)
        {
            Fail("evaluation database: " + problem);
        }

        if (isTest)
        {
            foreach (var problem in inputs.ReviewedLabelProblems(request.Target == EvaluationDatabaseTarget.Production))
            {
                Fail("labels: " + problem);
            }
        }

        var preHeldOut = await EvaluationVectors.ProjectVectorsAsync(db, heldOut, cancellationToken);
        if (request.Kind is (EvaluationProtocol.KindFormal or EvaluationProtocol.KindDevelopment) && preHeldOut.Count > 0)
        {
            Fail($"{preHeldOut.Count} held-out project vectors exist before the run; {request.Kind} runs require none.");
        }

        var employeeVectorsBefore = await EvaluationVectors.EmployeeVectorsAsync(db, cancellationToken);
        var pools = LabelPools.Compute(inputs.Dataset, inputs.Split).ToDictionary(p => p.Project.Id);
        var grades = inputs.Labels.Labels
            .Where(r => r.Status == LabelStatus.Reviewed && r.Grade is not null)
            .ToDictionary(r => (r.ProjectId, r.EmployeeId, r.Pool), r => r.Grade!.Value);
        var entries = isTest ? inputs.Split.Test : inputs.Split.Dev;
        var projectResults = new List<ProjectRun>();
        var latency = new List<LatencyRow>();
        var cold = new List<ColdQueryTiming>();
        var totals = new RefreshTotals();

        if (failures.Count == 0)
        {
            foreach (var entry in entries)
            {
                try
                {
                    var run = await RunProjectAsync(entry, request, latency, cold, totals, cancellationToken);
                    CheckPools(run, pools[entry.Id], inputs, Fail);
                    projectResults.Add(run);
                    log.Add($"{entry.Key}: candidates {run.Cold.Baseline.CandidateCount}, eligible {run.Cold.Baseline.EligibleCount}, repetitions identical.");
                }
                catch (EvaluationRunException ex)
                {
                    Fail($"{entry.Key}: {ex.Message}");
                    break;
                }
                catch (InvalidOperationException ex)
                {
                    Fail($"{entry.Key}: {ex.Message}");
                    break;
                }
            }
        }

        var employeeVectorsAfter = await EvaluationVectors.EmployeeVectorsAsync(db, cancellationToken);
        if (EvaluationVectors.SetSha256(employeeVectorsBefore) != EvaluationVectors.SetSha256(employeeVectorsAfter))
        {
            Fail("Employee vectors changed during the run.");
        }

        var postHeldOut = await EvaluationVectors.ProjectVectorsAsync(db, heldOut, cancellationToken);
        if (!isTest && postHeldOut.Count > 0)
        {
            Fail("A development run created held-out project vectors.");
        }

        var projects = projectResults.Select(r => Evaluate(r, request, pools[r.Entry.Id], grades, Fail)).ToList();
        var completed = failures.Count == 0;
        var aggregate = completed && isTest ? Aggregate(projects) : null;
        var rankingsCsv = completed ? RankingsCsv(projectResults, grades, isTest) : null;
        var metricsCsv = completed ? MetricsCsv(projects) : null;
        var latencyCsv = completed ? LatencyCsv(latency) : null;
        if (!completed)
        {
            // A failed run never carries metrics that could be read as results.
            projects = projects.Select(p => p with { Strategies = p.Strategies.Select(s => s with { Deterministic = null, Expected = null }).ToList() }).ToList();
        }

        var projectVectorIds = entries.Select(e => e.Id).ToList();
        var projectVectors = (await EvaluationVectors.ProjectVectorsAsync(db, projectVectorIds, cancellationToken))
            .Select(v => EvaluationVectors.ToRecord(v, Origin(request.Kind, isTest && heldOut.Contains(v.EntityId))))
            .OrderBy(v => v.EntityId, CanonicalUuidOrder.Instance).ToList();
        var identity = provider.Identity;
        var summary = new EvaluationSummary(
            EvaluationSummary.CurrentFormat,
            request.RunId,
            request.Kind,
            request.Split,
            completed ? EvaluationProtocol.StatusCompleted : EvaluationProtocol.StatusFailed,
            started,
            time.GetUtcNow(),
            request.Identity,
            new RunConfiguration(
                EligibilityRules.Version, ScoringV1.Version, RankingMetrics.Version, EvaluationProtocol.RunnerVersion, RankingMetrics.K,
                RankingMetrics.RelevantGrade, SemanticHybridScorer.StructuredWeight, SemanticHybridScorer.SemanticWeight,
                identity.ModelId, identity.ModelDigest, identity.TemplateVersion, identity.Dimensions, request.WarmRepetitions,
                request.Target.Database, EffectiveWeights),
            new RunDataset(inputs.Dataset.Version, inputs.Dataset.Sha256, inputs.Dataset.Employees.Count, inputs.Dataset.Projects.Count,
                inputs.LabelsSha256, inputs.SplitSha256, inputs.SampleSha256),
            projects,
            aggregate,
            completed ? Timing(latency, cold, request) : null,
            new EmbeddingProvenance(
                Policy(request.Kind, request.Identity.ReproducesRunId), identity.ModelId, identity.ModelDigest, identity.TemplateVersion, identity.Dimensions,
                employeeVectorsAfter.Count, EvaluationVectors.SetSha256(employeeVectorsAfter), projectVectors,
                totals.GenerationRequests, totals.IdentityRequests, totals.Generated, totals.Reused),
            failures,
            Notes(request),
            rankingsCsv is null ? null : Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(rankingsCsv))),
            request.Environment);
        log.Add($"Status: {summary.Status}.");
        return new EvaluationRunResult(summary, rankingsCsv, metricsCsv, latencyCsv, log);
    }

    public static readonly IReadOnlyList<string> EffectiveWeights =
    [
        "No positive minimum-experience gate: H = 0.27 + 0.24·P + 0.09·E + 0.40·S (R = 1 for every eligible candidate).",
        "Positive minimum-experience gate (E = 1 for every eligible candidate): H = 0.36 + 0.24·P + 0.40·S.",
    ];

    private async Task<ProjectRun> RunProjectAsync(SplitEntry entry, EvaluationRunRequest request, List<LatencyRow> latency, List<ColdQueryTiming> cold, RefreshTotals totals, CancellationToken ct)
    {
        var clock = Stopwatch.StartNew();
        var first = await ComputeAsync(entry.Id, includeSemantic: true, request.Authorization, ct);
        var firstMs = clock.Elapsed.TotalMilliseconds;
        totals.Add(first.Refresh);
        RequireComplete(first);
        if (request.Kind == EvaluationProtocol.KindFormal)
        {
            cold.Add(new ColdQueryTiming(entry.Id, Round(firstMs), (double)first.EmbeddingMs, first.Refresh?.GenerationRequests ?? 0, first.Refresh?.IdentityRequests ?? 0));
        }

        var baseline = await ComputeAsync(entry.Id, includeSemantic: false, request.Authorization, ct);
        SameBaseline(first, baseline);
        for (var r = 1; r <= request.WarmRepetitions; r++)
        {
            var order = r % 2 == 1 ? new[] { false, true } : [true, false];
            for (var position = 0; position < order.Length; position++)
            {
                var semantic = order[position];
                var sw = Stopwatch.StartNew();
                var c = await ComputeAsync(entry.Id, semantic, request.Authorization, ct);
                var ms = sw.Elapsed.TotalMilliseconds;
                if (semantic)
                {
                    totals.Add(c.Refresh);
                    RequireComplete(c);
                    if (c.Refresh is { } refresh && (refresh.Generated > 0 || refresh.GenerationRequests > 0))
                    {
                        throw new EvaluationRunException($"warm repetition {r} generated vectors; the cache was not stable.");
                    }

                    SameSemantic(first, c);
                }

                SameBaseline(first, c);
                latency.Add(new LatencyRow(entry.Key, entry.Id, r, semantic ? "semantic+hybrid" : "baseline", position + 1, first.Baseline.EligibleCount,
                    Round(ms), semantic ? (double)c.EmbeddingMs : null, semantic ? (double)c.RetrievalMs : null, (double)c.ScoringMs));
            }
        }

        return new ProjectRun(entry, first);
    }

    private async Task<MatchComputation> ComputeAsync(Guid projectId, bool includeSemantic, FrozenEvaluationAuthorization? auth, CancellationToken ct)
    {
        var result = auth is null
            ? await matching.ComputeAsync(projectId, includeSemantic, ct)
            : await matching.ComputeAsync(projectId, includeSemantic, auth, ct);
        return result ?? throw new EvaluationRunException("project not found in the evaluation database.");
    }

    private static void RequireComplete(MatchComputation c)
    {
        if (c.Baseline.EligibleCount > 0 && (!c.SemanticComplete || c.Failures.Count > 0))
        {
            var reasons = string.Join(", ", c.Failures.GroupBy(f => f.Category).Select(g => $"{g.Key} ×{g.Count()}"));
            throw new EvaluationRunException($"semantic/hybrid could not be completed ({(reasons.Length == 0 ? "unknown" : reasons)}); formal evaluation fails instead of falling back.");
        }
    }

    private static void SameBaseline(MatchComputation a, MatchComputation b)
    {
        if (!a.Baseline.Results.Select(r => (r.EmployeeId, r.ExactScore)).SequenceEqual(b.Baseline.Results.Select(r => (r.EmployeeId, r.ExactScore)))
            || a.Baseline.CandidateCount != b.Baseline.CandidateCount)
        {
            throw new EvaluationRunException("baseline ranking differed between repetitions.");
        }
    }

    private static void SameSemantic(MatchComputation a, MatchComputation b)
    {
        var sa = a.Semantic ?? [];
        var sb = b.Semantic ?? [];
        var ha = a.Hybrid ?? [];
        var hb = b.Hybrid ?? [];
        if (!sa.Select(s => (s.EmployeeId, s.Score)).SequenceEqual(sb.Select(s => (s.EmployeeId, s.Score)))
            || !ha.Select(h => (h.EmployeeId, h.Score)).SequenceEqual(hb.Select(h => (h.EmployeeId, h.Score))))
        {
            throw new EvaluationRunException("semantic or hybrid ranking differed between repetitions.");
        }
    }

    private static void CheckPools(ProjectRun run, ProjectPool filePool, EvaluationInputs inputs, Action<string> fail)
    {
        var c = run.Cold;
        var dbPool = c.Baseline.Results.Select(r => r.EmployeeId).ToHashSet();
        if (!dbPool.SetEquals(filePool.Eligible.Select(e => e.EmployeeId)))
        {
            fail($"{run.Entry.Key}: eligible pool in the database differs from the pool computed from the canonical files.");
        }

        if (c.Baseline.CandidateCount != inputs.Dataset.Employees.Count)
        {
            fail($"{run.Entry.Key}: candidate count {c.Baseline.CandidateCount} differs from the dataset ({inputs.Dataset.Employees.Count}).");
        }

        if (c.Baseline.EligibleCount > 0 && (!dbPool.SetEquals((c.Semantic ?? []).Select(s => s.EmployeeId)) || !dbPool.SetEquals((c.Hybrid ?? []).Select(h => h.EmployeeId))))
        {
            fail($"{run.Entry.Key}: strategies did not rank the identical eligible pool.");
        }
    }

    private static ProjectEvaluation Evaluate(ProjectRun run, EvaluationRunRequest request, ProjectPool filePool, Dictionary<(Guid, Guid, string), int> grades, Action<string> fail)
    {
        var c = run.Cold;
        var project = request.Inputs.Dataset.Projects.Single(p => p.Id == run.Entry.Id);
        var isTest = request.Split == EvaluationProtocol.TestSplit;
        var eligibleIds = c.Baseline.Results.Select(r => r.EmployeeId).ToList();
        var reviewed = eligibleIds.Count(id => grades.ContainsKey((run.Entry.Id, id, LabelPool.Eligible)));
        var complete = eligibleIds.Count > 0 && reviewed == eligibleIds.Count;
        string? exclusion = null;
        if (!isTest)
        {
            exclusion = "development project: unlabeled by design (D34); rankings and timing only";
        }
        else if (eligibleIds.Count == 0)
        {
            exclusion = "zero eligible candidates (reported separately)";
        }
        else if (!complete)
        {
            fail($"{run.Entry.Key}: {eligibleIds.Count - reviewed} eligible candidate(s) are unjudged; the formal run fails rather than treating them as irrelevant.");
            exclusion = "incomplete judgments";
        }

        var primary = isTest && exclusion is null;
        var strategies = new List<StrategyEvaluation>();
        foreach (var strategy in Strategies)
        {
            var (ids, groups) = Ranked(c, strategy);
            var topK = ids.Take(RankingMetrics.K).ToList();
            var expectedTies = groups.Where(g => g.Size > 1).ToList();
            MetricValues? det = null;
            ExpectedMetricValues? exp = null;
            if (primary)
            {
                var g = ids.Select(id => grades[(run.Entry.Id, id, LabelPool.Eligible)]).ToList();
                det = RankingMetrics.Deterministic(g);
                exp = RankingMetrics.Expected(g, groups);
            }

            strategies.Add(new StrategyEvaluation(strategy, topK, expectedTies.Count, expectedTies.Sum(t => t.Size),
                groups.Where(t => t.Straddles(RankingMetrics.K)).ToList(), Violations(c, topK), det, exp));
        }

        IneligibleSampleFinding? sample = null;
        if (isTest)
        {
            var sampled = request.Inputs.Sample.Projects.SingleOrDefault(p => p.ProjectId == run.Entry.Id)?.SampledIneligibleEmployeeIds ?? [];
            var still = sampled.Count(id => !eligibleIds.Contains(id));
            if (still != sampled.Count)
            {
                fail($"{run.Entry.Key}: a sampled ineligible candidate is eligible in the evaluation database.");
            }

            sample = new IneligibleSampleFinding(sampled.Count,
                sampled.Count(id => grades.TryGetValue((run.Entry.Id, id, LabelPool.IneligibleSample), out var gr) && RankingMetrics.IsRelevant(gr)), still);
        }

        SemanticSpread? spread = null;
        if (c.Semantic is { Count: > 0 } sem)
        {
            var s = sem.Select(x => x.Score).ToList();
            spread = new SemanticSpread(s.Min(), LatencyStatistics.Median(s), s.Max());
        }

        return new ProjectEvaluation(run.Entry.Id, run.Entry.Key, project.Name, request.Split, c.Baseline.CandidateCount, c.Baseline.EligibleCount,
            c.Baseline.ExcludedCount, project.MinimumYears, project.MinimumYears is > 0, reviewed, complete, primary, exclusion, strategies, sample, spread);
    }

    private static (List<Guid> Ids, IReadOnlyList<TieGroup> Groups) Ranked(MatchComputation c, string strategy)
    {
        switch (strategy)
        {
            case "baseline":
                var b = c.Baseline.Results;
                return (b.Select(r => r.EmployeeId).ToList(), RankingMetrics.TieGroups(b, (x, y) => x.ExactScore.CompareTo(y.ExactScore) == 0));
            case "semantic":
                var s = c.Semantic ?? [];
                return (s.Select(r => r.EmployeeId).ToList(), RankingMetrics.TieGroups(s, (x, y) => x.Score.Equals(y.Score)));
            default:
                var h = c.Hybrid ?? [];
                return (h.Select(r => r.EmployeeId).ToList(), RankingMetrics.TieGroups(h,
                    (x, y) => SemanticHybridScorer.ExactHybrid(x.Baseline, x.Semantic).CompareTo(SemanticHybridScorer.ExactHybrid(y.Baseline, y.Semantic)) == 0));
        }
    }

    /// <summary>Independent check from the snapshot: returned candidates missing any required skill (expected 0 by construction).</summary>
    private static int Violations(MatchComputation c, IReadOnlyList<Guid> topK)
    {
        var required = c.Snapshot.MatchProject.RequiredSkillIds;
        return topK.Count(id => !required.All(skill => c.Snapshot.Employees[id].Skills.Any(s => s.SkillId == skill)));
    }

    private static AggregateResults Aggregate(IReadOnlyList<ProjectEvaluation> projects)
    {
        var primary = projects.Where(p => p.InPrimaryMetrics).ToList();
        StrategyEvaluation S(ProjectEvaluation p, string name) => p.Strategies.Single(s => s.Strategy == name);
        var aggregates = Strategies.Select(name => new StrategyAggregate(
            name,
            RankingMetrics.Macro(primary.Select(p => (double?)S(p, name).Deterministic!.PrecisionAtK)),
            RankingMetrics.Macro(primary.Select(p => S(p, name).Deterministic!.RecallAtK)),
            RankingMetrics.Macro(primary.Select(p => S(p, name).Deterministic!.NdcgAtK)),
            RankingMetrics.Macro(primary.Select(p => (double?)S(p, name).Expected!.PrecisionAtK)),
            RankingMetrics.Macro(primary.Select(p => S(p, name).Expected!.RecallAtK)),
            RankingMetrics.Macro(primary.Select(p => S(p, name).Expected!.NdcgAtK)))).ToList();

        List<MetricDifference> Diff(Func<ProjectEvaluation, MetricValues?, ExpectedMetricValues?, (double?, double?, double?)> baseline) =>
        [
            new("precisionAt5", RankingMetrics.Difference(primary.Select(p => (baseline(p, S(p, "baseline").Deterministic, S(p, "baseline").Expected).Item1, (double?)S(p, "hybrid").Deterministic!.PrecisionAtK)))),
            new("recallAt5", RankingMetrics.Difference(primary.Select(p => (baseline(p, S(p, "baseline").Deterministic, S(p, "baseline").Expected).Item2, S(p, "hybrid").Deterministic!.RecallAtK)))),
            new("ndcgAt5", RankingMetrics.Difference(primary.Select(p => (baseline(p, S(p, "baseline").Deterministic, S(p, "baseline").Expected).Item3, S(p, "hybrid").Deterministic!.NdcgAtK)))),
        ];

        var vsDeterministic = Diff((_, d, _) => (d!.PrecisionAtK, d.RecallAtK, d.NdcgAtK));
        var vsExpected = Diff((_, _, e) => (e!.PrecisionAtK, e.RecallAtK, e.NdcgAtK));
        var baselineStrategies = primary.Select(p => S(p, "baseline")).ToList();
        return new AggregateResults(
            primary.Count,
            primary.Select(p => p.ProjectId).ToList(),
            aggregates,
            vsDeterministic,
            vsExpected,
            primary.Sum(p => p.Strategies.Sum(s => s.RequiredSkillViolations)),
            primary.Sum(p => p.Strategies.Sum(s => s.TopK.Count)),
            primary.Sum(p => p.IneligibleSample?.Sampled ?? 0),
            primary.Sum(p => p.IneligibleSample?.GradedRelevant ?? 0),
            new BaselineTieSummary(
                baselineStrategies.Count(s => s.TieGroupCount > 0),
                baselineStrategies.Count(s => s.StraddlingGroups.Count > 0),
                baselineStrategies.Sum(s => s.TiedCandidates),
                primary.Sum(p => p.EligibleCount)));
    }

    private static TimingSummary Timing(List<LatencyRow> rows, List<ColdQueryTiming> cold, EvaluationRunRequest request)
    {
        var baseline = rows.Where(r => r.Computation == "baseline").ToList();
        var semantic = rows.Where(r => r.Computation == "semantic+hybrid" && r.Eligible > 0).ToList();
        var matchedProjects = semantic.Select(r => r.ProjectId).ToHashSet();
        return new TimingSummary(
            LatencyStatistics.Method + "; warm repetitions alternate the computation order (odd: baseline first; even: semantic+hybrid first); the first computation of each project is excluded from warm samples; semantic+hybrid statistics exclude zero-eligible projects (explicitly), and baselineMatched covers exactly the projects in the semantic+hybrid statistics",
            request.WarmRepetitions,
            Stat(baseline, r => r.TotalMs)!,
            Stat(baseline.Where(r => matchedProjects.Contains(r.ProjectId)).ToList(), r => r.TotalMs),
            Stat(semantic, r => r.TotalMs),
            Stat(semantic, r => r.EmbeddingMs!.Value),
            Stat(semantic, r => r.RetrievalMs!.Value),
            Stat(semantic, r => r.ScoringMs),
            cold);
    }

    private static LatencyStat? Stat(List<LatencyRow> rows, Func<LatencyRow, double> value)
    {
        if (rows.Count == 0)
        {
            return null;
        }

        var samples = rows.Select(value).ToList();
        return new LatencyStat(rows.Select(r => r.ProjectId).Distinct().Count(), samples.Count, Round(LatencyStatistics.Median(samples)),
            Round(LatencyStatistics.P95(samples)), Round(samples.Min()), Round(samples.Max()));
    }

    private static double Round(double ms) => Math.Round(ms, 3);

    private static string Origin(string kind, bool heldOut) => heldOut
        ? kind == EvaluationProtocol.KindReproduction ? "reused-verified-frozen" : "generated-in-run"
        : "prepared-before-run";

    private static string Policy(string kind, string? reproduces) => kind switch
    {
        EvaluationProtocol.KindFormal => "Initial formal run: zero held-out project vectors before the run; each held-out query vector is generated once in this run (cold, timed separately) and reused by the warm repetitions. Employee and development-project vectors were prepared before the freeze and verified against it.",
        EvaluationProtocol.KindReproduction => $"Reproduction of run {reproduces}: reuses the verified frozen held-out vectors of that run (fingerprints must match). Not an independent cold-generation experiment.",
        _ => "Development smoke run: employee and development-project vectors prepared by `evaluate db prepare`; no held-out vector is generated or used.",
    };

    private static List<string> Notes(EvaluationRunRequest request)
    {
        var notes = new List<string>
        {
            "Ranking provider fee: $0 (local Ollama and PostgreSQL; no Claude calls). This is not a total computational cost.",
            "S = (c + 1) / 2 compresses the observed cosine range; see each project's semanticSpread.",
            "Exact comparison applies to computed scores; pgvector cosine distances are floating point (deterministic on one machine and software stack, not guaranteed bit-identical elsewhere).",
        };
        if (request.Split == EvaluationProtocol.DevSplit)
        {
            notes.Add("Development smoke run: development projects are unlabeled by design (D34), so no relevance metrics exist. Not an evaluation result.");
        }

        return notes;
    }

    private static string RankingsCsv(List<ProjectRun> runs, Dictionary<(Guid, Guid, string), int> grades, bool includeGrades)
    {
        var sb = new StringBuilder("project_key,project_id,strategy,rank,employee_id,score,structured_component,semantic_component,tie_group_start,tie_group_end,grade,relevant\n");
        foreach (var run in runs)
        {
            foreach (var strategy in Strategies)
            {
                var (ids, groups) = Ranked(run.Cold, strategy);
                for (var i = 0; i < ids.Count; i++)
                {
                    var rank = i + 1;
                    var group = groups.First(g => rank >= g.StartRank && rank <= g.EndRank);
                    var (score, structured, semantic) = strategy switch
                    {
                        "baseline" => (Inv(run.Cold.Baseline.Results[i].Score), string.Empty, string.Empty),
                        "semantic" => (run.Cold.Semantic![i].Score.ToString("R", CultureInfo.InvariantCulture), string.Empty, string.Empty),
                        _ => (Inv(run.Cold.Hybrid![i].Score), Inv(run.Cold.Hybrid[i].StructuredContribution), Inv(run.Cold.Hybrid[i].SemanticContribution)),
                    };
                    var grade = -1;
                    var hasGrade = includeGrades && grades.TryGetValue((run.Entry.Id, ids[i], LabelPool.Eligible), out grade);
                    sb.Append(CultureInfo.InvariantCulture, $"{run.Entry.Key},{run.Entry.Id:D},{strategy},{rank},{ids[i]:D},{score},{structured},{semantic},{group.StartRank},{group.EndRank},");
                    sb.Append(hasGrade ? grade.ToString(CultureInfo.InvariantCulture) : string.Empty).Append(',');
                    sb.Append(hasGrade ? (RankingMetrics.IsRelevant(grade) ? "1" : "0") : string.Empty).Append('\n');
                }
            }
        }

        return sb.ToString();
    }

    private static string MetricsCsv(IReadOnlyList<ProjectEvaluation> projects)
    {
        var sb = new StringBuilder("project_key,strategy,in_primary_metrics,eligible,returned,relevant_in_top5,relevant_in_pool,p_at_5,r_at_5,ndcg_at_5,expected_p_at_5,expected_r_at_5,expected_ndcg_at_5,tie_groups,tied_candidates,straddling_groups,required_skill_violations\n");
        foreach (var p in projects)
        {
            foreach (var s in p.Strategies)
            {
                var d = s.Deterministic;
                var e = s.Expected;
                sb.Append(CultureInfo.InvariantCulture,
                    $"{p.Key},{s.Strategy},{(p.InPrimaryMetrics ? 1 : 0)},{p.EligibleCount},{s.TopK.Count},{d?.RelevantInTopK.ToString(CultureInfo.InvariantCulture)},{d?.RelevantInPool.ToString(CultureInfo.InvariantCulture)},");
                sb.Append(CultureInfo.InvariantCulture, $"{R(d?.PrecisionAtK)},{R(d?.RecallAtK)},{R(d?.NdcgAtK)},{R(e?.PrecisionAtK)},{R(e?.RecallAtK)},{R(e?.NdcgAtK)},");
                sb.Append(CultureInfo.InvariantCulture, $"{s.TieGroupCount},{s.TiedCandidates},{string.Join(';', s.StraddlingGroups.Select(g => $"{g.StartRank}-{g.EndRank}"))},{s.RequiredSkillViolations}\n");
            }
        }

        return sb.ToString();
    }

    private static string LatencyCsv(List<LatencyRow> rows)
    {
        var sb = new StringBuilder("project_key,repetition,computation,order_position,eligible,total_ms,embedding_check_ms,retrieval_ms,scoring_ms\n");
        foreach (var r in rows)
        {
            sb.Append(CultureInfo.InvariantCulture,
                $"{r.ProjectKey},{r.Repetition},{r.Computation},{r.OrderPosition},{r.Eligible},{R(r.TotalMs)},{R(r.EmbeddingMs)},{R(r.RetrievalMs)},{R(r.ScoringMs)}\n");
        }

        return sb.ToString();
    }

    private static string Inv(decimal value) => value.ToString(CultureInfo.InvariantCulture);

    private static string R(double? value) => value?.ToString("R", CultureInfo.InvariantCulture) ?? string.Empty;

    private sealed record ProjectRun(SplitEntry Entry, MatchComputation Cold);

    private sealed record LatencyRow(string ProjectKey, Guid ProjectId, int Repetition, string Computation, int OrderPosition, int Eligible, double TotalMs, double? EmbeddingMs, double? RetrievalMs, double ScoringMs);

    private sealed class RefreshTotals
    {
        public int GenerationRequests { get; private set; }

        public int IdentityRequests { get; private set; }

        public int Generated { get; private set; }

        public int Reused { get; private set; }

        public void Add(EmbeddingRefreshReport? r)
        {
            if (r is null)
            {
                return;
            }

            GenerationRequests += r.GenerationRequests;
            IdentityRequests += r.IdentityRequests;
            Generated += r.Generated;
            Reused += r.Reused;
        }
    }
}

public sealed class EvaluationRunException(string message) : Exception(message);
