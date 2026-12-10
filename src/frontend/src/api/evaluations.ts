import { useQuery } from '@tanstack/react-query';
import { ApiError, apiFetch } from './client';

// Hand-written types for the read-only evaluation API (API_SPEC; SM-06, D89). Values come only from persisted
// run artifacts (summary.json); the browser never runs, freezes or modifies an evaluation.

export type RunKind = 'formal' | 'reproduction' | 'development';
export type RunStatus = 'completed' | 'failed';

export interface EvaluationRunListItem {
  runId: string;
  kind: RunKind;
  split: 'dev' | 'test';
  status: RunStatus;
  startedAt: string;
  finishedAt: string;
  implementationCommit: string | null;
  freezeCommit: string | null;
  manifestSha256: string | null;
  primaryProjects: number | null;
}

export interface MetricValues {
  poolSize: number;
  returned: number;
  relevantInTopK: number;
  relevantInPool: number;
  precisionAtK: number;
  recallAtK: number | null;
  dcgAtK: number;
  idealDcgAtK: number;
  ndcgAtK: number | null;
}

export interface TieGroup {
  startRank: number;
  endRank: number;
}

export interface ExpectedMetricValues {
  expectedRelevantInTopK: number;
  precisionAtK: number;
  recallAtK: number | null;
  dcgAtK: number;
  ndcgAtK: number | null;
  tieGroupCount: number;
  tiedCandidates: number;
  straddlingGroups: TieGroup[];
}

export interface StrategyEvaluation {
  strategy: 'baseline' | 'semantic' | 'hybrid';
  topK: string[];
  tieGroupCount: number;
  tiedCandidates: number;
  straddlingGroups: TieGroup[];
  requiredSkillViolations: number;
  deterministic: MetricValues | null;
  expected: ExpectedMetricValues | null;
}

export interface ProjectEvaluation {
  projectId: string;
  key: string;
  name: string;
  split: string;
  candidateCount: number;
  eligibleCount: number;
  excludedCount: number;
  minimumYears: number | null;
  experienceSaturated: boolean;
  reviewedEligibleLabels: number;
  coverageComplete: boolean;
  inPrimaryMetrics: boolean;
  exclusionReason: string | null;
  strategies: StrategyEvaluation[];
  ineligibleSample: { sampled: number; gradedRelevant: number; stillIneligible: number } | null;
  semanticSpread: { minS: number; medianS: number; maxS: number } | null;
}

export interface MacroValue {
  mean: number | null;
  defined: number;
  undefined: number;
}

export interface StrategyAggregate {
  strategy: string;
  precisionAtK: MacroValue;
  recallAtK: MacroValue;
  ndcgAtK: MacroValue;
  expectedPrecisionAtK: MacroValue;
  expectedRecallAtK: MacroValue;
  expectedNdcgAtK: MacroValue;
}

export interface DifferenceSummary {
  meanDifference: number | null;
  projects: number;
  better: number;
  equal: number;
  worse: number;
}

export interface AggregateResults {
  primaryProjects: number;
  primaryProjectIds: string[];
  strategies: StrategyAggregate[];
  hybridMinusBaseline: { metric: string; summary: DifferenceSummary }[];
  hybridMinusExpectedBaseline: { metric: string; summary: DifferenceSummary }[];
  requiredSkillViolations: number;
  resultsReturned: number;
  ineligibleSampled: number;
  ineligibleSampledGradedRelevant: number;
  baselineTies: { projectsWithTies: number; projectsWithStraddlingTie: number; tiedCandidates: number; eligibleCandidates: number };
}

export interface LatencyStat {
  projects: number;
  samples: number;
  medianMs: number;
  p95Ms: number;
  minMs: number;
  maxMs: number;
}

export interface TimingSummary {
  method: string;
  warmRepetitions: number;
  baseline: LatencyStat;
  /** Baseline over exactly the projects in the semantic+hybrid statistics (zero-eligible projects excluded). */
  baselineMatched: LatencyStat | null;
  semanticHybridTotal: LatencyStat | null;
  semanticHybridEmbeddingCheck: LatencyStat | null;
  semanticHybridRetrieval: LatencyStat | null;
  semanticHybridScoring: LatencyStat | null;
  coldQueryGeneration: { projectId: string; totalMs: number; embeddingMs: number; generationRequests: number; identityRequests: number }[];
}

export interface EvaluationSummary {
  format: string;
  runId: string;
  kind: RunKind;
  split: 'dev' | 'test';
  status: RunStatus;
  startedAt: string;
  finishedAt: string;
  identity: {
    headCommit: string;
    buildCommit: string;
    implementationCommit: string | null;
    freezeCommit: string | null;
    manifestSha256: string | null;
    reproducesRunId: string | null;
  };
  configuration: {
    eligibilityVersion: string;
    scoringVersion: string;
    metricsVersion: string;
    runnerVersion: string;
    k: number;
    relevantGrade: number;
    structuredWeight: number;
    semanticWeight: number;
    modelId: string;
    modelDigest: string;
    templateVersion: string;
    dimensions: number;
    warmRepetitions: number;
    database: string;
    effectiveWeights: string[];
  };
  dataset: { version: string; sha256: string; employees: number; projects: number; labelsSha256: string; splitSha256: string; ineligibleSampleSha256: string };
  projects: ProjectEvaluation[];
  aggregate: AggregateResults | null;
  timing: TimingSummary | null;
  embeddings: { policy: string; generationRequests: number; identityRequests: number; generated: number; reused: number } | null;
  failures: string[];
  notes: string[];
  rankingsSha256: string | null;
}

export interface ExtractionSmokeRecord {
  source: string;
  model: string;
  agentRequests: number;
  successfulRequests: number;
  failedRequests: number;
  knownEstimatedUsd: number;
  unknownCostNote: string;
  pricingSource: string;
  pricingAsOf: string;
  notes: string[];
}

export function useEvaluationRuns() {
  return useQuery({
    queryKey: ['evaluations'],
    queryFn: ({ signal }) => apiFetch<EvaluationRunListItem[]>('/api/evaluations', { signal }),
  });
}

export function useEvaluation(runId: string | undefined) {
  return useQuery({
    queryKey: ['evaluations', runId],
    queryFn: ({ signal }) => apiFetch<EvaluationSummary>(`/api/evaluations/${encodeURIComponent(runId ?? '')}`, { signal }),
    enabled: runId !== undefined,
  });
}

/** The recorded SM-05 extraction smoke test, or null when no record exists (404). */
export function useExtractionSmoke() {
  return useQuery({
    queryKey: ['evaluations', 'extraction-smoke'],
    queryFn: async ({ signal }) => {
      try {
        return await apiFetch<ExtractionSmokeRecord>('/api/evaluations/extraction-smoke', { signal });
      } catch (e) {
        if (e instanceof ApiError && e.status === 404) return null;
        throw e;
      }
    },
  });
}
