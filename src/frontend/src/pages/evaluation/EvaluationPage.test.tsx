import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
import type { EvaluationRunListItem, EvaluationSummary, MetricValues, ProjectEvaluation, StrategyAggregate, StrategyEvaluation } from '../../api/evaluations';
import { mockApi, problem } from '../../test/apiMock';
import { jsonResponse } from '../../test/healthFixtures';
import { renderApp } from '../../test/renderApp';
import { deriveDashboard, formatPercent, formatScore } from './evaluationView';

// TEST-ONLY fixtures: invented numbers, deliberately different from the real formal run, so the page is shown to be
// data-driven. They include an unchanged and a worse project, a semantic-only win, an excluded project and violations.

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
  primaryProjects: 3,
};
const failedRun: EvaluationRunListItem = { ...formalRun, runId: '20261211T000000Z-test-formal-cccccccccccc', status: 'failed', primaryProjects: null };

type M = [precision: number, relevantInTopK: number, recall: number | null, relevantInPool: number, ndcg: number];
const values = ([precisionAtK, relevantInTopK, recallAtK, relevantInPool, ndcgAtK]: M): MetricValues => ({
  poolSize: 9,
  returned: 5,
  relevantInTopK,
  relevantInPool,
  precisionAtK,
  recallAtK,
  dcgAtK: 1,
  idealDcgAtK: 1,
  ndcgAtK,
});
const strategy = (name: StrategyEvaluation['strategy'], m: M | null): StrategyEvaluation => ({
  strategy: name,
  topK: [],
  tieGroupCount: 0,
  tiedCandidates: 0,
  straddlingGroups: [],
  requiredSkillViolations: 0,
  deterministic: m ? values(m) : null,
  expected: null,
});
const project = (id: string, name: string, b: M | null, s: M | null, h: M | null, reviewed: number): ProjectEvaluation => ({
  projectId: id,
  key: `prj-fixture-${id}`,
  name,
  split: 'test',
  candidateCount: 40,
  eligibleCount: reviewed,
  excludedCount: 40 - reviewed,
  minimumYears: null,
  experienceSaturated: false,
  reviewedEligibleLabels: reviewed,
  coverageComplete: true,
  inPrimaryMetrics: b !== null,
  exclusionReason: b === null ? 'No eligible candidates' : null,
  strategies: [strategy('baseline', b), strategy('semantic', s), strategy('hybrid', h)],
  ineligibleSample: { sampled: 5, gradedRelevant: 0, stillIneligible: 5 },
  semanticSpread: null,
});

const projects = [
  project('p1', 'Warehouse Robotics Upgrade', [0.6, 3, 0.5, 6, 0.7], [0.8, 4, 4 / 6, 6, 0.82], [0.8, 4, 4 / 6, 6, 0.85], 6),
  project('p2', 'Clinic Scheduling Portal', [0.4, 2, 1, 2, 0.9], [0.2, 1, 0.5, 2, 0.6], [0.4, 2, 1, 2, 0.9], 2),
  project('p3', 'Fleet Telemetry Pipeline', [0.6, 3, 0.75, 4, 0.8], [0.6, 3, 0.75, 4, 0.95], [0.6, 3, 0.75, 4, 0.75], 5),
  project('p4', 'Legacy Billing Migration', null, null, null, 0),
];
const mean = (xs: number[]) => xs.reduce((a, b) => a + b, 0) / xs.length;
const macro = (key: 'baseline' | 'semantic' | 'hybrid', field: 'precisionAtK' | 'recallAtK' | 'ndcgAtK') => ({
  mean: mean(projects.slice(0, 3).map((p) => p.strategies.find((s) => s.strategy === key)!.deterministic![field] as number)),
  defined: 3,
  undefined: 0,
});
const aggregateFor = (key: 'baseline' | 'semantic' | 'hybrid', tieAwareNdcg?: number) => ({
  strategy: key,
  precisionAtK: macro(key, 'precisionAtK'),
  recallAtK: macro(key, 'recallAtK'),
  ndcgAtK: macro(key, 'ndcgAtK'),
  expectedPrecisionAtK: macro(key, 'precisionAtK'),
  expectedRecallAtK: macro(key, 'recallAtK'),
  expectedNdcgAtK: tieAwareNdcg === undefined ? macro(key, 'ndcgAtK') : { mean: tieAwareNdcg, defined: 3, undefined: 0 },
});
const diff = (better: number, equal: number, worse: number) => ({ meanDifference: 0.01, projects: better + equal + worse, better, equal, worse });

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
    effectiveWeights: ['H = 0.36 + 0.24·P + 0.40·S'],
  },
  dataset: { version: 'synthetic-v1', sha256: 'a'.repeat(64), employees: 40, projects: 12, labelsSha256: 'b'.repeat(64), splitSha256: 'c', ineligibleSampleSha256: 'd' },
  projects,
  aggregate: {
    primaryProjects: 3,
    primaryProjectIds: ['p1', 'p2', 'p3'],
    strategies: [aggregateFor('baseline', 0.78), aggregateFor('semantic'), aggregateFor('hybrid')],
    hybridMinusBaseline: [
      { metric: 'precisionAt5', summary: diff(1, 2, 0) },
      { metric: 'recallAt5', summary: diff(1, 2, 0) },
      { metric: 'ndcgAt5', summary: diff(1, 1, 1) },
    ],
    hybridMinusExpectedBaseline: [
      { metric: 'precisionAt5', summary: diff(1, 2, 0) },
      { metric: 'recallAt5', summary: diff(1, 2, 0) },
      { metric: 'ndcgAt5', summary: diff(2, 0, 1) },
    ],
    requiredSkillViolations: 2,
    resultsReturned: 45,
    ineligibleSampled: 15,
    ineligibleSampledGradedRelevant: 3,
    baselineTies: { projectsWithTies: 2, projectsWithStraddlingTie: 1, tiedCandidates: 7, eligibleCandidates: 13 },
  },
  timing: {
    method: 'fixture timing method',
    warmRepetitions: 5,
    baseline: { projects: 3, samples: 15, medianMs: 12.5, p95Ms: 20.25, minMs: 9, maxMs: 25 },
    baselineMatched: null,
    semanticHybridTotal: { projects: 3, samples: 15, medianMs: 40, p95Ms: 61, minMs: 30, maxMs: 70 },
    semanticHybridEmbeddingCheck: null,
    semanticHybridRetrieval: null,
    semanticHybridScoring: null,
    coldQueryGeneration: [{ projectId: 'p1', totalMs: 300, embeddingMs: 250, generationRequests: 1, identityRequests: 2 }],
  },
  embeddings: { policy: 'fixture embedding policy', generationRequests: 3, identityRequests: 9, generated: 3, reused: 0 },
  failures: [],
  notes: ['Ranking provider fee: $0 (local).'],
  rankingsSha256: '9'.repeat(64),
};

function serve(detail: EvaluationSummary = summary, list: EvaluationRunListItem[] = [formalRun, failedRun, devRun]) {
  return mockApi({
    'GET /api/evaluations': () => jsonResponse(list),
    [`GET /api/evaluations/${formalRun.runId}`]: () => jsonResponse(detail),
  });
}

const onlyGets = (fetchMock: ReturnType<typeof mockApi>) => fetchMock.mock.calls.every(([, init]) => (init?.method ?? 'GET').toUpperCase() === 'GET');
const listItems = (name: string) => within(screen.getByRole('list', { name })).getAllByRole('listitem');
const itemText = (name: string) => listItems(name).map((li) => li.textContent);

async function renderResults(detail?: EvaluationSummary) {
  const fetchMock = serve(detail);
  renderApp('/evaluation');
  await screen.findByRole('heading', { name: 'Which approach performed best?' });
  return fetchMock;
}

describe('Evaluation page (general audience)', () => {
  it('renders the redesigned page for a completed formal run, with the synthetic notice still visible', async () => {
    await renderResults();
    expect(screen.getByRole('heading', { level: 1, name: 'Evaluation Results' })).toBeInTheDocument();
    expect(screen.getByRole('heading', { level: 2, name: 'Does AI improve project matching?' })).toBeInTheDocument();
    for (const h of ['How matching works', 'How we tested it', 'Which approach performed best?', 'Why hybrid matching helps', 'Results by project']) {
      expect(screen.getByRole('heading', { level: 2, name: h })).toBeInTheDocument();
    }
    expect(screen.getByText(/across 4 test projects/)).toBeInTheDocument();
    expect(screen.getByRole('contentinfo')).toHaveTextContent(/Demonstration using fictional employee and project data/);
  });

  it('derives the headline cards from the evaluation data', async () => {
    await renderResults();
    const cards = screen.getByRole('region', { name: 'Key results' });
    expect(within(cards).getByText('60%')).toBeInTheDocument(); // hybrid suitable share (fixture)
    expect(within(cards).getByText('Up from 53.3% with traditional matching')).toBeInTheDocument();
    expect(within(cards).getByText('1 of 3')).toBeInTheDocument();
    expect(within(cards).getByText('1 unchanged, 1 worse')).toBeInTheDocument();
    expect(within(cards).getByText('2')).toBeInTheDocument();
    expect(within(cards).getByText('Across 45 recommendations')).toBeInTheDocument();
    expect(within(cards).getAllByText('Hybrid vs. traditional')).toHaveLength(2);
  });

  it('shows all three approaches with percentages for shares and scores out of 100 for ranking quality', async () => {
    await renderResults();
    expect(itemText('Suitable recommendations by approach')).toEqual(['Traditional53.3%', 'AI-powered53.3%', 'Hybrid60%']);
    expect(itemText('Suitable employees found by approach')).toEqual(['Traditional75%', 'AI-powered63.9%', 'Hybrid80.6%']);
    expect(itemText('Ranking quality by approach')).toEqual(['Traditional80.0/100', 'AI-powered79.0/100', 'Hybrid83.3/100']);
    expect(itemText('Ranking quality by approach').join('')).not.toContain('%');
    expect(screen.getByText('Hybrid matching found 9 suitable recommendations out of 15, compared with 8 for traditional matching.')).toBeInTheDocument();
    expect(screen.getByText('Hybrid matching found the maximum possible number of suitable employees in 1 of 3 projects.')).toBeInTheDocument();
    expect(screen.getByText('Hybrid matching improved ranking quality in 1 of 3 projects and was lower in 1.')).toBeInTheDocument();
    expect(screen.getByText(/60% Traditional/)).toBeInTheDocument();
    expect(screen.getByText(/40% AI-powered/)).toBeInTheDocument();
  });

  it('uses the tie-aware traditional score for the identical-scores comparison', async () => {
    await renderResults();
    expect(itemText('Ranking quality after accounting for identical scores')).toEqual(['Traditional, accounting for ties78.0/100', 'Hybrid83.3/100']);
    expect(screen.getByText('Hybrid matching still achieved better overall ranking quality after accounting for identical scores.')).toBeInTheDocument();
    expect(screen.getByText(/Illustrative example — not an evaluation record/)).toBeInTheDocument();
  });

  it('counts improved, unchanged and worse projects without hiding the unfavorable one', async () => {
    await renderResults();
    const tiles = listItems('Ranking quality by project, hybrid compared with traditional');
    expect(tiles.map((t) => t.getAttribute('aria-label'))).toEqual([
      'Warehouse Robotics Upgrade: improved',
      'Clinic Scheduling Portal: unchanged',
      'Fleet Telemetry Pipeline: worse',
    ]);
    expect(screen.getByText('1 Improved | 1 Unchanged | 1 Worse')).toBeInTheDocument();
    expect(screen.getByText(/improved ranking quality in 1, matched traditional performance in 1 and was lower in 1 project\./)).toBeInTheDocument();
    // The mixed result (and the violations) means the positive conclusion is not shown.
    expect(screen.getByText(/gave mixed results/)).toBeInTheDocument();
  });

  it('keeps individual project results collapsed until expanded, then shows every project and approach', async () => {
    const user = userEvent.setup();
    await renderResults();
    const toggle = screen.getByRole('button', { name: 'View individual project results' });
    expect(toggle).toHaveAttribute('aria-expanded', 'false');
    expect(screen.queryByRole('article', { name: 'Clinic Scheduling Portal' })).not.toBeInTheDocument();

    await user.click(toggle);
    for (const name of ['Warehouse Robotics Upgrade', 'Clinic Scheduling Portal', 'Fleet Telemetry Pipeline', 'Legacy Billing Migration']) {
      expect(await screen.findByRole('article', { name })).toBeInTheDocument();
    }
    expect(within(screen.getByRole('article', { name: 'Legacy Billing Migration' })).getByText('Not included in the results')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Ranking quality' })).toHaveAttribute('aria-pressed', 'true');

    const fleet = screen.getByRole('article', { name: 'Fleet Telemetry Pipeline' });
    expect(within(fleet).getByText('Worse')).toBeInTheDocument();
    // AI-only outperformed hybrid here, and it stays visible.
    expect(itemText('Fleet Telemetry Pipeline: Ranking quality')).toEqual(['Traditional80.0/100', 'AI-powered95.0/100', 'Hybrid75.0/100']);
  });

  it('switches the per-project measurement', async () => {
    const user = userEvent.setup();
    await renderResults();
    await user.click(screen.getByRole('button', { name: 'View individual project results' }));
    await user.click(await screen.findByRole('button', { name: 'Suitable employees found' }));
    expect(itemText('Warehouse Robotics Upgrade: Suitable employees found')).toEqual(['Traditional50%', 'AI-powered66.7%', 'Hybrid66.7%']);
    expect(within(screen.getByRole('article', { name: 'Fleet Telemetry Pipeline' })).getByText('Unchanged')).toBeInTheDocument();
    await user.click(screen.getByRole('button', { name: 'Suitable recommendations' }));
    expect(itemText('Clinic Scheduling Portal: Suitable recommendations')).toEqual(['Traditional40%', 'AI-powered20%', 'Hybrid40%']);
  });

  it('handles missing optional values without inventing numbers', async () => {
    const [baseline, semantic, hybrid] = summary.aggregate!.strategies as [StrategyAggregate, StrategyAggregate, StrategyAggregate];
    const missing: EvaluationSummary = {
      ...summary,
      projects: summary.projects.map((p) => ({ ...p, strategies: p.strategies.map((s) => (s.strategy === 'hybrid' && s.deterministic ? { ...s, deterministic: { ...s.deterministic, recallAtK: null } } : s)) })),
      aggregate: {
        ...summary.aggregate!,
        strategies: [baseline, { ...semantic, recallAtK: { mean: null, defined: 0, undefined: 3 } }, hybrid],
        hybridMinusBaseline: [],
      },
    };
    await renderResults(missing);
    expect(itemText('Suitable employees found by approach')).toContain('AI-poweredNot available');
    expect(screen.queryByText(/maximum possible number/)).not.toBeInTheDocument();
    expect(screen.queryByText(/improved ranking quality in \d+ of/)).not.toBeInTheDocument();
    expect(within(screen.getByRole('region', { name: 'Key results' })).getByText('Not available')).toBeInTheDocument();
  });

  it('removes technical identifiers, latency, cost and methodology from the page and never starts a run', async () => {
    const user = userEvent.setup();
    const fetchMock = await renderResults();
    await user.click(screen.getByRole('button', { name: 'View individual project results' }));
    for (const name of ['Suitable employees found', 'Suitable recommendations', 'Ranking quality']) await user.click(await screen.findByRole('button', { name }));
    await user.click(screen.getByRole('button', { name: 'View individual project results' }));
    const text = document.body.textContent ?? '';
    for (const banned of [formalRun.runId, devRun.runId, 'cccccccccccc', 'eeeeeeeeeeee', 'embeddinggemma', 'scoring-v1', 'eligibility-v1', 'tmpl-v1', '768', 'Latency', 'latency', ' ms', '$', 'Cost', 'Method and limitations', 'Runs found', 'Run and freeze', 'evaluate run', 'SHA', 'P@5', 'NDCG', 'development smoke run', 'sampled', 'fixture timing method']) {
      expect(text).not.toContain(banned);
    }
    expect(onlyGets(fetchMock)).toBe(true);
    expect(fetchMock.mock.calls.every(([url]) => String(url).includes('/api/evaluations'))).toBe(true);
  });

  it('shows a plain empty state when only development or failed runs exist', async () => {
    const fetchMock = serve(summary, [failedRun, devRun]);
    renderApp('/evaluation');
    expect(await screen.findByText('Evaluation results are not available yet.')).toBeInTheDocument();
    expect(document.body.textContent).not.toContain(devRun.runId);
    expect(screen.queryByText(/%/)).not.toBeInTheDocument();
    expect(fetchMock.mock.calls.some(([url]) => String(url).includes(formalRun.runId))).toBe(false);
  });

  it('shows the empty state for a formal summary without results', async () => {
    serve({ ...summary, status: 'failed', aggregate: null, failures: ['Internal failure detail /tmp/x'] });
    renderApp('/evaluation');
    expect(await screen.findByText('Evaluation results are not available yet.')).toBeInTheDocument();
    expect(document.body.textContent).not.toContain('/tmp/x');
  });

  it('shows a loading state, then a non-technical error with a retry', async () => {
    mockApi({ 'GET /api/evaluations': () => new Promise<Response>(() => {}) });
    const { unmount } = renderApp('/evaluation');
    expect(await screen.findByText('Loading evaluation results…')).toBeInTheDocument();
    unmount();

    mockApi({ 'GET /api/evaluations': () => problem(500, 'Npgsql stack trace at /Users/x/file.cs') });
    renderApp('/evaluation');
    expect(await screen.findByText(/Evaluation results couldn’t be loaded right now/)).toBeInTheDocument();
    expect(document.body.textContent).not.toContain('Npgsql');
    expect(screen.getByRole('button', { name: 'Try again' })).toBeInTheDocument();
  });

  it('shows an error when the run detail cannot be loaded', async () => {
    mockApi({
      'GET /api/evaluations': () => jsonResponse([formalRun]),
      [`GET /api/evaluations/${formalRun.runId}`]: () => problem(404, 'Not found'),
    });
    renderApp('/evaluation');
    await waitFor(() => expect(screen.getByText(/Evaluation results couldn’t be loaded right now/)).toBeInTheDocument());
  });
});

describe('evaluation display helpers', () => {
  it('formats shares as percentages and ranking quality as a score out of 100, from full precision', () => {
    expect(formatPercent(0.94)).toBe('94%');
    expect(formatPercent(0.5925793650793649)).toBe('59.3%');
    expect(formatPercent(0.623531746031746)).toBe('62.4%');
    expect(formatPercent(null)).toBe('Not available');
    expect(formatScore(0.8848024579008058)).toBe('88.5/100');
    expect(formatScore(0.9013294612959131)).toBe('90.1/100');
    expect(formatScore(undefined)).toBe('Not available');
  });

  it('derives counts from per-project data and returns null for a summary without results', () => {
    const d = deriveDashboard(summary)!;
    expect(d.suitable).toEqual({ slots: 15, counts: { baseline: 8, semantic: 8, hybrid: 9 } });
    expect(d.hybridMaxFound).toEqual({ achieved: 1, projects: 3 });
    expect(d.reviewedCombinations).toBe(13 + 20);
    expect(d.projectCount).toBe(4);
    expect(d.employees).toBe(40);
    expect(d.violations).toEqual({ count: 2, recommendations: 45 });
    expect(d.rankingVsTraditional).toEqual({ better: 1, equal: 1, worse: 1, projects: 3 });
    expect(deriveDashboard({ ...summary, aggregate: null })).toBeNull();
  });
});
