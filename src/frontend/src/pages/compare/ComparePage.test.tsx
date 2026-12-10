import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
import type { MatchOptions, MatchResponse, MatchResult, StrategyColumn } from '../../api/matches';
import { mockApi, page, problem } from '../../test/apiMock';
import { jsonResponse } from '../../test/healthFixtures';
import { renderApp } from '../../test/renderApp';

// TEST-ONLY fixtures (fictional). They mirror the API contract; no real ranking output.
const devId = '11111111-1111-4111-8111-111111111111';
const otherId = '33333333-3333-4333-8333-333333333333';
const lockedId = '22222222-2222-4222-8222-222222222222';
const avery = 'eeeeeeee-0000-4000-8000-000000000001';
const blake = 'eeeeeeee-0000-4000-8000-000000000002';
const casey = 'eeeeeeee-0000-4000-8000-000000000003';

const options = (overrides: Partial<MatchOptions['heldOutGuard']> = {}): MatchOptions => ({
  scoringVersion: 'scoring-v1',
  eligibilityVersion: 'eligibility-v1',
  defaultTopK: 5,
  maxTopK: 20,
  strategies: (['baseline', 'semantic', 'hybrid', 'compare'] as const).map((name) => ({ name, available: true, note: null })),
  heldOutGuard: { enabled: true, status: 'valid', error: null, lockedProjectIds: [lockedId], ...overrides },
  embedding: {
    model: 'embeddinggemma:latest',
    modelDigest: 'sha256:85462619ee721b466c5927d109d4cb765861907d5417b9109caebc4e614679f1',
    templateVersion: 'tmpl-v1',
    dimensions: 768,
    structuredWeight: 0.6,
    verificationStatus: 'ok',
    verifiedAt: '2026-12-08T00:00:00Z',
  },
});

const listItem = (id: string, name: string) => ({
  id,
  name,
  status: 'Active',
  minimumYears: null,
  availabilityRequired: false,
  requiredSkills: ['Java'],
  preferredSkills: ['Apache Kafka'],
  startDate: null,
  endDate: null,
  archivedAt: null,
});

const detail = (id: string, name: string) => ({
  ...listItem(id, name),
  description: 'Fictional project.',
  skills: [
    { skillId: 'java', skillName: 'Java', kind: 'Required', notes: null },
    { skillId: 'kafka', skillName: 'Apache Kafka', kind: 'Preferred', notes: null },
  ],
  createdAt: '2026-12-08T00:00:00Z',
  updatedAt: '2026-12-08T00:00:00Z',
});

function result(employeeId: string, name: string, rank: number, score: number, extra: Partial<MatchResult> = {}): MatchResult {
  return {
    employeeId,
    displayName: name,
    rank,
    score,
    structuredScore: 72.5,
    semanticScore: null,
    matchedRequired: [{ skillId: 'java', name: 'Java' }],
    matchedPreferred: [],
    missingPreferred: [{ skillId: 'kafka', name: 'Apache Kafka' }],
    experienceFactor: 1,
    components: { required: 1, preferred: 0, experience: 1, targetYears: 5, totalYears: 6, contributions: { required: 45, preferred: 0, experience: 15 } },
    tieSize: 1,
    availability: 'Available',
    explanation: 'Confirmed required skills: Java (1 of 1). This is a relative compatibility score for ranking, not a probability of success.',
    limitations: ['Semantic similarity compares the project text with the profile text.'],
    evidence: [{ skillId: 'java', name: 'Java', kind: 'Required', source: 'manual', excerpt: null }],
    semantic: null,
    hybrid: null,
    ranks: { baseline: rank, semantic: null, hybrid: null, poolSize: 13 },
    ...extra,
  };
}

const semanticDetail = { cosineDistance: 0.4, cosineSimilarity: 0.6, score: 0.8, points: 80 };
const hybridDetail = { structuredWeight: 0.6, semanticWeight: 0.4, structuredPoints: 43.5, semanticPoints: 32, score: 75.5 };

const column = (strategy: StrategyColumn['strategy'], results: MatchResult[], status: StrategyColumn['status'] = 'ok', warnings: string[] = []): StrategyColumn => ({
  strategy,
  status,
  warnings,
  results,
});

const baselineColumn = column('baseline', [result(blake, 'Blake Example', 1, 85), result(avery, 'Avery Example', 2, 72.5, { tieSize: 2 })]);
const hybridColumn = column('hybrid', [
  result(avery, 'Avery Example', 1, 75.5, { semantic: semanticDetail, hybrid: hybridDetail, semanticScore: 80, ranks: { baseline: 2, semantic: 1, hybrid: 1, poolSize: 13 } }),
  result(casey, 'Casey Example', 2, 70.1, { semantic: semanticDetail, hybrid: hybridDetail, semanticScore: 80, ranks: { baseline: 8, semantic: 2, hybrid: 2, poolSize: 13 } }),
]);
const semanticColumn = column('semantic', [result(avery, 'Avery Example', 1, 80, { semantic: semanticDetail, semanticScore: 80 })]);

const embeddingRun: NonNullable<MatchResponse['embedding']> = {
  model: 'embeddinggemma:latest',
  modelDigest: 'sha256:85462619ee721b466c5927d109d4cb765861907d5417b9109caebc4e614679f1',
  templateVersion: 'tmpl-v1',
  dimensions: 768,
  generated: 0,
  reused: 14,
  failed: 0,
  generationRequests: 0,
  identityRequests: 0,
  promptEvalCountTotal: null,
  snapshotRetried: false,
  failures: [],
  note: null,
};

const response = (projectId: string, overrides: Partial<MatchResponse> = {}): MatchResponse => ({
  requestedStrategy: 'compare',
  effectiveStrategy: 'compare',
  status: 'ok',
  warnings: [],
  projectId,
  projectName: 'Dev Ledger',
  candidateCount: 4,
  eligibleCount: 13,
  excludedCount: 2,
  excludedByGate: { missingRequiredSkill: 2, experienceUnknown: 0, experienceBelowMinimum: 0, availabilityNotAvailable: 1 },
  config: {
    scoringVersion: 'scoring-v1',
    eligibilityVersion: 'eligibility-v1',
    weights: { required: 0.45, preferred: 0.4, experience: 0.15 },
    targetYears: 5,
    structuredWeight: 0.6,
    k: 5,
    model: 'embeddinggemma:latest',
    modelDigest: 'sha256:85462619ee721b466c5927d109d4cb765861907d5417b9109caebc4e614679f1',
    templateVersion: 'tmpl-v1',
  },
  timing: { totalMs: 12.3, scoringMs: 0.4, embeddingMs: 8.1, retrievalMs: 2.2 },
  results: [],
  embedding: embeddingRun,
  columns: { baseline: baselineColumn, hybrid: hybridColumn, semantic: semanticColumn },
  ...overrides,
});

const emptyColumns = () => {
  const empty = column('baseline', [], 'noEligibleCandidates');
  return { baseline: empty, hybrid: { ...empty, strategy: 'hybrid' as const }, semantic: { ...empty, strategy: 'semantic' as const } };
};

function baseRoutes(extra: Record<string, Parameters<typeof mockApi>[0][string]> = {}, guard = options()) {
  return mockApi({
    'GET /api/matches/options': () => jsonResponse(guard),
    'GET /api/projects': () => jsonResponse(page([listItem(devId, 'Dev Ledger'), listItem(otherId, 'Other Dev'), listItem(lockedId, 'Held Out')])),
    [`GET /api/projects/${devId}`]: () => jsonResponse(detail(devId, 'Dev Ledger')),
    [`GET /api/projects/${otherId}`]: () => jsonResponse(detail(otherId, 'Other Dev')),
    ...extra,
  });
}

const matchCalls = (fetchMock: ReturnType<typeof mockApi>) =>
  fetchMock.mock.calls.filter(([url, init]) => String(url).includes('/api/matches') && (init?.method ?? 'GET') === 'POST');

async function chooseProject(name: RegExp) {
  const select = await screen.findByLabelText('Project');
  await waitFor(() => expect(within(select).getByRole('option', { name })).toBeInTheDocument());
  await userEvent.selectOptions(select, within(select).getByRole('option', { name }));
}

const region = (name: string) => screen.getByRole('region', { name });
const hybridRegion = 'Hybrid (60% traditional + 40% AI-powered) results';

describe('Compare Matches (baseline vs hybrid)', () => {
  it('runs one compare request on explicit action and shows baseline and hybrid side by side', async () => {
    const fetchMock = baseRoutes({ 'POST /api/matches': () => jsonResponse(response(devId)) });
    renderApp('/compare');

    await chooseProject(/Dev Ledger/);
    expect(await screen.findByRole('region', { name: 'Project requirements' })).toHaveTextContent('Java');
    expect(matchCalls(fetchMock)).toHaveLength(0);

    await userEvent.click(screen.getByRole('button', { name: 'Run matching' }));
    const baseline = await screen.findByRole('region', { name: 'Traditional results' });
    const hybrid = region(hybridRegion);
    expect(JSON.parse(String(matchCalls(fetchMock)[0]?.[1]?.body))).toEqual({ projectId: devId, strategy: 'compare', topK: 5 });

    expect(within(baseline).getByRole('link', { name: 'Avery Example' })).toHaveAttribute('href', `/employees/${avery}`);
    expect(within(baseline).getByText('Compatibility score 72.5 / 100')).toBeInTheDocument();
    expect(within(baseline).getByText('Tied (2)')).toBeInTheDocument();
    expect(within(hybrid).getByText('Hybrid score 75.5 / 100')).toBeInTheDocument();
    expect(within(hybrid).getByText('▲ 1 vs traditional')).toBeInTheDocument();
    // Casey is not in the displayed baseline list: the actual full-pool rank is shown and labeled, never invented.
    expect(within(hybrid).getByText('Traditional rank 8 of 13 (outside top 5)')).toBeInTheDocument();
    expect(within(hybrid).getAllByText('Missing preferred: Apache Kafka').length).toBeGreaterThan(0);

    const summary = region('Matching summary');
    expect(within(summary).getByText(/eligible of 4 active employees/)).toHaveTextContent('13 eligible of 4 active employees · 2 excluded by hard gates');
    expect(within(summary).getByText(/can add up to more than the excluded total/)).toBeInTheDocument();
    expect(within(summary).getByText(/generated 0 · reused 14/)).toBeInTheDocument();
    expect(within(summary).getByText(/hybrid traditional weight 0.6 \(fixed\)/)).toBeInTheDocument();
    expect(screen.getByRole('contentinfo')).toHaveTextContent('SkillMatch AI — Demonstration using fictional employee and project data.');
    expect(screen.queryByRole('region', { name: 'AI-powered results' })).not.toBeInTheDocument();

    await userEvent.click(within(hybrid).getAllByRole('button', { name: 'Show score explanation' })[0]!);
    const hybridTable = await within(hybrid).findByRole('table', { name: 'Hybrid breakdown for Avery Example' });
    expect(within(hybridTable).getByText('Hybrid (not a probability)')).toBeInTheDocument();
    expect(within(hybridTable).getByText('43.50')).toBeInTheDocument();
    expect(within(hybridTable).getByText('32.00')).toBeInTheDocument();
    expect(within(hybrid).getByRole('table', { name: 'Score breakdown for Avery Example' })).toHaveTextContent('Traditional compatibility B');
  });

  it('shows the AI-powered column only when toggled', async () => {
    baseRoutes({ 'POST /api/matches': () => jsonResponse(response(devId)) });
    renderApp(`/compare?projectId=${devId}`);
    await userEvent.click(await screen.findByLabelText('Show AI-powered matching column'));
    await userEvent.click(screen.getByRole('button', { name: 'Run matching' }));
    const semantic = await screen.findByRole('region', { name: 'AI-powered results' });
    expect(within(semantic).getByText('AI-powered score 80.0 / 100')).toBeInTheDocument();
  });

  it('shows a truthful fallback: baseline column only, hybrid and semantic unavailable', async () => {
    baseRoutes({
      'POST /api/matches': () =>
        jsonResponse(
          response(devId, {
            status: 'semanticUnavailable',
            embedding: {
              ...embeddingRun,
              failed: 2,
              failures: [
                { entityType: 'employee', entityId: avery, category: 'ProviderUnavailable' },
                { entityType: 'project', entityId: devId, category: 'ProviderUnavailable' },
              ],
            },
            columns: {
              baseline: baselineColumn,
              hybrid: column('hybrid', [], 'unavailable', ['Unavailable: 2 embedding(s) could not be completed.']),
              semantic: column('semantic', [], 'unavailable', ['Unavailable: 2 embedding(s) could not be completed.']),
            },
          }),
        ),
    });
    renderApp(`/compare?projectId=${devId}`);
    await userEvent.click(await screen.findByRole('button', { name: 'Run matching' }));
    const banner = await screen.findByText(/AI-powered and hybrid rankings are unavailable for this run\./);
    expect(banner.closest('[role="alert"]')).toHaveTextContent('2 embedding(s) could not be completed (ProviderUnavailable)');
    const hybrid = region(hybridRegion);
    expect(within(hybrid).getByText(/traditional results are not substituted/)).toBeInTheDocument();
    expect(within(hybrid).queryByRole('link')).not.toBeInTheDocument();
    expect(within(region('Traditional results')).getByRole('link', { name: 'Avery Example' })).toBeInTheDocument();
  });

  it('shows the no-eligible-candidates state with gate counts', async () => {
    baseRoutes({
      'POST /api/matches': () =>
        jsonResponse(
          response(devId, {
            status: 'noEligibleCandidates',
            eligibleCount: 0,
            excludedCount: 4,
            warnings: ['No active employee passes all eligibility gates for this project.'],
            excludedByGate: { missingRequiredSkill: 3, experienceUnknown: 1, experienceBelowMinimum: 2, availabilityNotAvailable: 0 },
            columns: emptyColumns(),
          }),
        ),
    });
    renderApp(`/compare?projectId=${devId}`);
    await userEvent.click(await screen.findByRole('button', { name: 'Run matching' }));
    expect((await screen.findAllByText(/No eligible candidates\. 4 active employee/)).length).toBe(2);
    expect(screen.getByText('Missing a required skill: 3')).toBeInTheDocument();
    expect(screen.getByText('Below minimum years: 2')).toBeInTheDocument();
  });

  it('shows an error with retry', async () => {
    let calls = 0;
    baseRoutes({
      'POST /api/matches': () => {
        calls += 1;
        return calls === 1 ? problem(500, 'An error occurred while processing your request.') : jsonResponse(response(devId));
      },
    });
    renderApp(`/compare?projectId=${devId}`);
    await userEvent.click(await screen.findByRole('button', { name: 'Run matching' }));
    expect(await screen.findByText('Matching failed.')).toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'Retry' }));
    expect((await screen.findAllByRole('link', { name: 'Avery Example' })).length).toBeGreaterThan(0);
  });

  it('disables held-out projects in the selector and shows the backend lock message on 409', async () => {
    const fetchMock = baseRoutes({
      'POST /api/matches': () => problem(409, 'This is a held-out test project. Interactive ranking is locked.', undefined, { code: 'heldOutProjectLocked' }),
    });
    renderApp('/compare');
    const select = await screen.findByLabelText('Project');
    expect(await within(select).findByRole('option', { name: /Held Out \(Active\) — reserved for testing/ })).toBeDisabled();

    await chooseProject(/Other Dev/);
    await userEvent.click(screen.getByRole('button', { name: 'Run matching' }));
    expect(await screen.findByText('This project is reserved for evaluation and can’t be used for matching.')).toBeInTheDocument();
    expect(matchCalls(fetchMock)).toHaveLength(1);

    renderApp(`/compare?projectId=${lockedId}`);
    expect(await screen.findByText('This project is reserved for evaluation and can’t be used for matching.')).toBeInTheDocument();
  });

  it('offers every non-archived project status in the selector, like the API', async () => {
    mockApi({
      'GET /api/matches/options': () => jsonResponse(options({ lockedProjectIds: [] })),
      'GET /api/projects': (url) => {
        expect(url.searchParams.has('status')).toBe(false);
        expect(url.searchParams.has('includeArchived')).toBe(false);
        return jsonResponse(page([{ ...listItem(devId, 'Draft Project'), status: 'Draft' }, { ...listItem(otherId, 'Completed Project'), status: 'Completed' }]));
      },
    });
    renderApp('/compare');
    const select = await screen.findByLabelText('Project');
    expect(await within(select).findByRole('option', { name: 'Draft Project (Draft)' })).toBeEnabled();
    expect(within(select).getByRole('option', { name: 'Completed Project (Completed)' })).toBeEnabled();
  });

  it('refuses to run when the guard configuration is invalid', async () => {
    baseRoutes({}, options({ status: 'invalid', error: 'split file not found', lockedProjectIds: [] }));
    renderApp(`/compare?projectId=${devId}`);
    expect(await screen.findByText(/list of projects reserved for testing could not be loaded/)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Run matching' })).toBeDisabled();
  });

  it('clears results on a new selection and never shows a late response under another project', async () => {
    let release: (r: Response) => void = () => {};
    const fetchMock = baseRoutes({
      'POST /api/matches': (_url, init) => {
        const request = JSON.parse(String(init?.body)) as { projectId: string };
        if (request.projectId === devId) {
          return new Promise<Response>((resolve) => {
            release = resolve;
          });
        }
        return jsonResponse(response(otherId, { status: 'noEligibleCandidates', eligibleCount: 0, columns: emptyColumns() }));
      },
    });
    renderApp(`/compare?projectId=${devId}`);
    await userEvent.click(await screen.findByRole('button', { name: 'Run matching' }));
    expect(await screen.findByText(/Running matching…/)).toBeInTheDocument();

    await chooseProject(/Other Dev/);
    release(jsonResponse(response(devId)));
    await waitFor(() => expect(matchCalls(fetchMock)).toHaveLength(1));
    await new Promise((r) => setTimeout(r, 20));
    expect(screen.queryByRole('link', { name: 'Avery Example' })).not.toBeInTheDocument();
    expect(screen.queryByText(/Running matching…/)).not.toBeInTheDocument();
    expect(screen.getByText(/Nothing runs automatically/)).toBeInTheDocument();

    await userEvent.click(screen.getByRole('button', { name: 'Run matching' }));
    expect((await screen.findAllByText(/No eligible candidates/)).length).toBeGreaterThan(0);
    await userEvent.selectOptions(screen.getByLabelText('Show top'), '10');
    expect(screen.queryByText(/No eligible candidates/)).not.toBeInTheDocument();
  });
});
