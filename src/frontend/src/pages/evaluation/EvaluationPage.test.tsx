import { screen, within } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import type { EvaluationRunListItem, EvaluationSummary, StrategyEvaluation } from '../../api/evaluations';
import { mockApi, problem } from '../../test/apiMock';
import { jsonResponse } from '../../test/healthFixtures';
import { renderApp } from '../../test/renderApp';

// TEST-ONLY fixtures: invented numbers for rendering checks. They are not evaluation results.

const devRun: EvaluationRunListItem = {
  runId: '20261210T000000Z-dev-development-aaaaaaaaaaaa',
  kind: 'development',
  split: 'dev',
  status: 'completed',
  startedAt: '2026-12-10T00:00:00Z',
  finishedAt: '2026-12-10T00:01:00Z',
  implementationCommit: null,
  freezeCommit: null,
  manifestSha256: null,
  primaryProjects: null,
};

const formalRun: EvaluationRunListItem = {
  ...devRun,
  runId: '20261212T000000Z-test-formal-bbbbbbbbbbbb',
  kind: 'formal',
  split: 'test',
  implementationCommit: 'c'.repeat(40),
  freezeCommit: 'f'.repeat(40),
  manifestSha256: 'e'.repeat(64),
  primaryProjects: 2,
};

const failedRun: EvaluationRunListItem = { ...formalRun, runId: '20261211T000000Z-test-formal-cccccccccccc', status: 'failed', primaryProjects: null };

const macro = (mean: number | null, defined: number, undefinedCount = 0) => ({ mean, defined, undefined: undefinedCount });
const diff = (meanDifference: number, better: number, equal: number, worse: number) => ({ meanDifference, projects: better + equal + worse, better, equal, worse });

function strategy(name: StrategyEvaluation['strategy'], p: number, r: number | null): StrategyEvaluation {
  return {
    strategy: name,
    topK: [],
    tieGroupCount: name === 'baseline' ? 2 : 0,
    tiedCandidates: name === 'baseline' ? 4 : 0,
    straddlingGroups: name === 'baseline' ? [{ startRank: 4, endRank: 6 }] : [],
    requiredSkillViolations: 0,
    deterministic: { poolSize: 6, returned: 5, relevantInTopK: 2, relevantInPool: 3, precisionAtK: p, recallAtK: r, dcgAtK: 1, idealDcgAtK: 2, ndcgAtK: 0.5 },
    expected: null,
  };
}

const summary: EvaluationSummary = {
  format: 'eval-summary-v1',
  runId: formalRun.runId,
  kind: 'formal',
  split: 'test',
  status: 'completed',
  startedAt: formalRun.startedAt,
  finishedAt: formalRun.finishedAt,
  identity: { headCommit: 'f'.repeat(40), buildCommit: 'f'.repeat(40), implementationCommit: 'c'.repeat(40), freezeCommit: 'f'.repeat(40), manifestSha256: 'e'.repeat(64), reproducesRunId: null },
  configuration: {
    eligibilityVersion: 'eligibility-v1',
    scoringVersion: 'scoring-v1',
    metricsVersion: 'metrics-v1',
    runnerVersion: 'eval-runner-v1',
    k: 5,
    relevantGrade: 2,
    structuredWeight: 0.6,
    semanticWeight: 0.4,
    modelId: 'embeddinggemma:latest',
    modelDigest: 'sha256:' + '8'.repeat(64),
    templateVersion: 'tmpl-v1',
    dimensions: 768,
    warmRepetitions: 5,
    database: 'skillmatch_eval',
    effectiveWeights: [],
  },
  dataset: { version: 'synthetic-v1', sha256: 'a'.repeat(64), employees: 80, projects: 15, labelsSha256: 'b'.repeat(64), splitSha256: 'c', ineligibleSampleSha256: 'd' },
  projects: [
    {
      projectId: 'p1',
      key: 'prj-fixture-1',
      name: 'Fixture 1',
      split: 'test',
      candidateCount: 80,
      eligibleCount: 6,
      excludedCount: 74,
      minimumYears: 5,
      experienceSaturated: true,
      reviewedEligibleLabels: 6,
      coverageComplete: true,
      inPrimaryMetrics: true,
      exclusionReason: null,
      strategies: [strategy('baseline', 0.4, 0.5), strategy('semantic', 0.2, null), strategy('hybrid', 0.6, 0.75)],
      ineligibleSample: { sampled: 5, gradedRelevant: 1, stillIneligible: 5 },
      semanticSpread: { minS: 0.7, medianS: 0.75, maxS: 0.8 },
    },
  ],
  aggregate: {
    primaryProjects: 2,
    primaryProjectIds: ['p1', 'p2'],
    strategies: [
      { strategy: 'baseline', precisionAtK: macro(0.4, 2), recallAtK: macro(0.5, 2), ndcgAtK: macro(0.55, 2), expectedPrecisionAtK: macro(0.38, 2), expectedRecallAtK: macro(0.48, 2), expectedNdcgAtK: macro(0.52, 2) },
      { strategy: 'semantic', precisionAtK: macro(0.2, 2), recallAtK: macro(null, 0, 2), ndcgAtK: macro(0.3, 2), expectedPrecisionAtK: macro(0.2, 2), expectedRecallAtK: macro(null, 0, 2), expectedNdcgAtK: macro(0.3, 2) },
      { strategy: 'hybrid', precisionAtK: macro(0.6, 2), recallAtK: macro(0.75, 2), ndcgAtK: macro(0.7, 2), expectedPrecisionAtK: macro(0.6, 2), expectedRecallAtK: macro(0.75, 2), expectedNdcgAtK: macro(0.7, 2) },
    ],
    hybridMinusBaseline: [
      { metric: 'precisionAt5', summary: diff(0.2, 1, 1, 0) },
      { metric: 'recallAt5', summary: diff(0.25, 1, 1, 0) },
      { metric: 'ndcgAt5', summary: diff(-0.05, 0, 1, 1) },
    ],
    hybridMinusExpectedBaseline: [
      { metric: 'precisionAt5', summary: diff(0.22, 1, 1, 0) },
      { metric: 'recallAt5', summary: diff(0.27, 1, 1, 0) },
      { metric: 'ndcgAt5', summary: diff(0.18, 1, 1, 0) },
    ],
    requiredSkillViolations: 0,
    resultsReturned: 30,
    ineligibleSampled: 10,
    ineligibleSampledGradedRelevant: 1,
    baselineTies: { projectsWithTies: 2, projectsWithStraddlingTie: 1, tiedCandidates: 7, eligibleCandidates: 12 },
  },
  timing: {
    method: 'fixture method',
    warmRepetitions: 5,
    baseline: { projects: 10, samples: 50, medianMs: 12.5, p95Ms: 20.25, minMs: 9, maxMs: 25 },
    baselineMatched: { projects: 9, samples: 45, medianMs: 12.75, p95Ms: 20.5, minMs: 9, maxMs: 25 },
    semanticHybridTotal: { projects: 9, samples: 45, medianMs: 40, p95Ms: 61, minMs: 30, maxMs: 70 },
    semanticHybridEmbeddingCheck: { projects: 9, samples: 45, medianMs: 10, p95Ms: 15, minMs: 8, maxMs: 16 },
    semanticHybridRetrieval: { projects: 9, samples: 45, medianMs: 5, p95Ms: 6, minMs: 4, maxMs: 7 },
    semanticHybridScoring: { projects: 9, samples: 45, medianMs: 1, p95Ms: 2, minMs: 1, maxMs: 2 },
    coldQueryGeneration: [{ projectId: 'p1', totalMs: 300, embeddingMs: 250, generationRequests: 1, identityRequests: 2 }],
  },
  embeddings: { policy: 'Initial formal run policy text.', generationRequests: 10, identityRequests: 70, generated: 10, reused: 0 },
  failures: [],
  notes: [],
  rankingsSha256: '9'.repeat(64),
};

const smoke = {
  source: 'PROGRESS SM-05',
  model: 'claude-haiku-5-5',
  agentRequests: 4,
  successfulRequests: 3,
  failedRequests: 1,
  knownEstimatedUsd: 0.00068,
  unknownCostNote: 'The rate-limited request has unknown cost.',
  pricingSource: 'x',
  pricingAsOf: '2026-12-08',
  notes: [],
};

function onlyGets(fetchMock: ReturnType<typeof mockApi>) {
  return fetchMock.mock.calls.every(([, init]) => (init?.method ?? 'GET').toUpperCase() === 'GET');
}

describe('Evaluation page', () => {
  it('shows a labeled pending state without numbers when no formal run exists', async () => {
    const fetchMock = mockApi({
      'GET /api/evaluations': () => jsonResponse([devRun]),
      'GET /api/evaluations/extraction-smoke': () => problem(404, 'No record'),
    });
    renderApp('/evaluation');
    expect(await screen.findByText(/Pending — no completed formal evaluation run exists yet/)).toBeInTheDocument();
    expect(screen.getByText('development smoke run — not a result')).toBeInTheDocument();
    expect(screen.queryByRole('table', { name: 'Aggregate metrics' })).not.toBeInTheDocument();
    expect(screen.getByText(/Separate extraction smoke test: no record found/)).toBeInTheDocument();
    expect(screen.queryByRole('button')).not.toBeInTheDocument(); // nothing can be executed from the browser
    expect(onlyGets(fetchMock)).toBe(true);
  });

  it('discloses failed formal runs and never shows their metrics', async () => {
    mockApi({
      'GET /api/evaluations': () => jsonResponse([failedRun]),
      'GET /api/evaluations/extraction-smoke': () => problem(404, 'No record'),
    });
    renderApp('/evaluation');
    expect(await screen.findByText(/1 formal run failed and produced no results/)).toBeInTheDocument();
    expect(screen.getByText(/Pending — no completed formal evaluation run/)).toBeInTheDocument();
    expect(screen.getByText('formal · failed')).toBeInTheDocument();
    expect(screen.queryByRole('table', { name: 'Aggregate metrics' })).not.toBeInTheDocument();
  });

  it('renders a completed formal run with denominators, undefined values, tie-aware figures and limitations', async () => {
    const fetchMock = mockApi({
      'GET /api/evaluations': () => jsonResponse([formalRun, failedRun, devRun]),
      [`GET /api/evaluations/${formalRun.runId}`]: () => jsonResponse(summary),
      'GET /api/evaluations/extraction-smoke': () => jsonResponse(smoke),
    });
    renderApp('/evaluation');
    const aggregate = await screen.findByRole('table', { name: 'Aggregate metrics' });
    const semanticRow = within(aggregate).getByText('Semantic only (diagnostic)').closest('tr')!;
    expect(within(semanticRow).getAllByText('undefined (n = 0, 2 undefined)')).toHaveLength(2);
    const hybridRow = within(aggregate).getByText('Hybrid (w = 0.60)').closest('tr')!;
    expect(within(hybridRow).getAllByText('0.600 (n = 2)')).toHaveLength(2);
    expect(within(aggregate).getByText('0.380 (n = 2)')).toBeInTheDocument(); // tie-aware baseline P@5

    const vsDeterministic = screen.getByRole('table', { name: 'Hybrid − baseline (deterministic UUID-ordered baseline)' });
    expect(within(vsDeterministic).getByText('-0.050')).toBeInTheDocument();
    expect(within(vsDeterministic).getByText('0 / 1 / 1 of 2')).toBeInTheDocument();
    expect(screen.getByRole('table', { name: 'Hybrid − tie-aware expected baseline' })).toBeInTheDocument();
    expect(screen.getByText(/Required-skill violations: 0 of 30 returned results/)).toBeInTheDocument();
    expect(screen.getByText(/1 of 10 sampled \(a sample finding, not a population rate/)).toBeInTheDocument();

    const perProject = screen.getByRole('table', { name: 'Per-project comparison' });
    expect(within(perProject).getByText(/prj-fixture-1 \(E = 1: minimum years\)/)).toBeInTheDocument();
    expect(within(perProject).getByText('0.200 / undefined / 0.500')).toBeInTheDocument();
    expect(within(perProject).getByText('2 (1)')).toBeInTheDocument();

    expect(screen.getByText(/Baseline computation, all projects: median 12.5 ms · P95 20.3 ms \(n = 50 from 10 projects\)/)).toBeInTheDocument();
    expect(screen.getByText(/Baseline computation, matched projects: median 12.8 ms · P95 20.5 ms \(n = 45 from 9 projects\)/)).toBeInTheDocument();
    expect(screen.getByText(/Semantic \+ hybrid computation \(zero-eligible projects excluded\): median 40.0 ms · P95 61.0 ms \(n = 45 from 9 projects\)/)).toBeInTheDocument();
    expect(screen.getByText(/Implementation commit \(C\)/)).toHaveTextContent('cccccccccccc');
    expect(screen.getByText(/\$0 provider fee/)).toBeInTheDocument();
    expect(screen.getByText(/known estimated cost \$0\.000680/)).toBeInTheDocument();
    expect(screen.getByText(/The rate-limited request has unknown cost/)).toBeInTheDocument();
    expect(screen.getByText(/0.36 \+ 0.24·P \+ 0.40·S/)).toBeInTheDocument();
    expect(screen.getByText(/one human reviewer/)).toBeInTheDocument();
    expect(screen.getByText('displayed below')).toBeInTheDocument();
    expect(screen.queryByRole('button')).not.toBeInTheDocument();
    expect(onlyGets(fetchMock)).toBe(true);
  });
});
