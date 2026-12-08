import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
import type { MatchOptions, MatchResponse } from '../../api/matches';
import { mockApi, page, problem } from '../../test/apiMock';
import { jsonResponse } from '../../test/healthFixtures';
import { renderApp } from '../../test/renderApp';

// TEST-ONLY fixtures (fictional). They mirror the API contract; no real ranking output.
const devId = '11111111-1111-4111-8111-111111111111';
const otherId = '33333333-3333-4333-8333-333333333333';
const lockedId = '22222222-2222-4222-8222-222222222222';

const options = (overrides: Partial<MatchOptions['heldOutGuard']> = {}): MatchOptions => ({
  scoringVersion: 'scoring-v1',
  eligibilityVersion: 'eligibility-v1',
  defaultTopK: 5,
  maxTopK: 20,
  strategies: [
    { name: 'baseline', available: true, note: null },
    { name: 'semantic', available: false, note: 'Available from SM-04.' },
    { name: 'hybrid', available: false, note: 'Available from SM-04.' },
    { name: 'compare', available: false, note: 'Available from SM-04.' },
  ],
  heldOutGuard: { enabled: true, status: 'valid', error: null, lockedProjectIds: [lockedId], ...overrides },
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

const response = (projectId: string, overrides: Partial<MatchResponse> = {}): MatchResponse => ({
  requestedStrategy: 'baseline',
  effectiveStrategy: 'baseline',
  status: 'ok',
  warnings: [],
  projectId,
  projectName: 'Dev Ledger',
  candidateCount: 4,
  eligibleCount: 2,
  excludedCount: 2,
  excludedByGate: { missingRequiredSkill: 2, experienceUnknown: 0, experienceBelowMinimum: 0, availabilityNotAvailable: 1 },
  config: {
    scoringVersion: 'scoring-v1',
    eligibilityVersion: 'eligibility-v1',
    weights: { required: 0.45, preferred: 0.4, experience: 0.15 },
    targetYears: 5,
    structuredWeight: null,
    k: 5,
    model: null,
    modelDigest: null,
    templateVersion: null,
  },
  timing: { totalMs: 12.3, scoringMs: 0.4 },
  results: [
    {
      employeeId: 'eeeeeeee-0000-4000-8000-000000000001',
      displayName: 'Avery Example',
      rank: 1,
      score: 72.5,
      structuredScore: 72.5,
      semanticScore: null,
      matchedRequired: [{ skillId: 'java', name: 'Java' }],
      matchedPreferred: [],
      missingPreferred: [{ skillId: 'kafka', name: 'Apache Kafka' }],
      experienceFactor: 1,
      components: { required: 1, preferred: 0, experience: 1, targetYears: 5, totalYears: 6, contributions: { required: 45, preferred: 0, experience: 15 } },
      tieSize: 2,
      availability: 'Available',
      explanation: 'Confirmed required skills: Java (1 of 1). Compatibility 60.0 / 100. This is a relative compatibility score for ranking, not a probability of success.',
      limitations: ['Tied with 1 other eligible candidate(s) on exactly the same score.'],
      evidence: [{ skillId: 'java', name: 'Java', kind: 'Required', source: 'manual', excerpt: null }],
    },
  ],
  ...overrides,
});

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

describe('Compare Matches (baseline)', () => {
  it('runs only on explicit action and shows ranked results with an expandable explanation', async () => {
    const fetchMock = baseRoutes({ 'POST /api/matches': () => jsonResponse(response(devId)) });
    renderApp('/compare');

    await chooseProject(/Dev Ledger/);
    expect(await screen.findByRole('region', { name: 'Project requirements' })).toHaveTextContent('Java');
    expect(matchCalls(fetchMock)).toHaveLength(0);

    await userEvent.click(screen.getByRole('button', { name: 'Run matching' }));
    const link = await screen.findByRole('link', { name: 'Avery Example' });
    expect(link).toHaveAttribute('href', '/employees/eeeeeeee-0000-4000-8000-000000000001');
    expect(screen.getByText('Compatibility 72.5 / 100')).toBeInTheDocument();
    expect(screen.getByText('Tied (2)')).toBeInTheDocument();
    expect(screen.getByText('Missing preferred: Apache Kafka')).toBeInTheDocument();
    expect(screen.getByText(/eligible of 4 active employees/)).toHaveTextContent('2 eligible of 4 active employees · 2 excluded by hard gates');
    expect(screen.getByText(/can add up to more than the excluded total/)).toBeInTheDocument();
    expect(screen.getByRole('note')).toHaveTextContent('Synthetic demo — advisory recommendations only.');

    const body = JSON.parse(String(matchCalls(fetchMock)[0]?.[1]?.body)) as Record<string, unknown>;
    expect(body).toEqual({ projectId: devId, strategy: 'baseline', topK: 5 });

    await userEvent.click(screen.getByRole('button', { name: 'Show score explanation' }));
    const table = await screen.findByRole('table', { name: 'Score breakdown for Avery Example' });
    expect(within(table).getByText('Compatibility (not a probability)')).toBeInTheDocument();
    expect(screen.getByText(/not a probability of success/)).toBeInTheDocument();
    expect(screen.getByText(/Tied with 1 other/)).toBeInTheDocument();
  });

  it('shows the no-eligible-candidates state with gate counts', async () => {
    baseRoutes({
      'POST /api/matches': () =>
        jsonResponse(
          response(devId, {
            status: 'noEligibleCandidates',
            eligibleCount: 0,
            excludedCount: 4,
            results: [],
            warnings: ['No active employee passes all eligibility gates for this project.'],
            excludedByGate: { missingRequiredSkill: 3, experienceUnknown: 1, experienceBelowMinimum: 2, availabilityNotAvailable: 0 },
          }),
        ),
    });
    renderApp(`/compare?projectId=${devId}`);
    await userEvent.click(await screen.findByRole('button', { name: 'Run matching' }));
    expect(await screen.findByText(/No eligible candidates\. 4 active employee/)).toBeInTheDocument();
    expect(screen.getByText('Missing a required skill: 3')).toBeInTheDocument();
    expect(screen.getByText('Below minimum years: 2')).toBeInTheDocument();
    expect(screen.queryByRole('list', { name: 'Ranked candidates' })).not.toBeInTheDocument();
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
    expect(await screen.findByRole('link', { name: 'Avery Example' })).toBeInTheDocument();
  });

  it('disables held-out projects in the selector and shows the backend lock message on 409', async () => {
    const fetchMock = baseRoutes({
      'POST /api/matches': () => problem(409, 'This is a held-out test project. Interactive ranking is locked.', undefined, { code: 'heldOutProjectLocked' }),
    });
    renderApp('/compare');
    const select = await screen.findByLabelText('Project');
    const lockedOption = await within(select).findByRole('option', { name: /Held Out \(Active\) — held-out, locked/ });
    expect(lockedOption).toBeDisabled();

    // The backend enforces the lock independently of the UI state.
    await chooseProject(/Other Dev/);
    await userEvent.click(screen.getByRole('button', { name: 'Run matching' }));
    expect(await screen.findByText(/held-out test project/)).toBeInTheDocument();
    expect(matchCalls(fetchMock)).toHaveLength(1);

    // Navigating directly to a locked project never offers to run it.
    renderApp(`/compare?projectId=${lockedId}`);
    expect(await screen.findByText(/Interactive ranking is locked until the evaluation freeze/)).toBeInTheDocument();
  });

  it('offers every non-archived project status in the selector, like the API', async () => {
    mockApi({
      'GET /api/matches/options': () => jsonResponse(options({ lockedProjectIds: [] })),
      'GET /api/projects': (url) => {
        // The selector must not filter by status or include archived projects.
        expect(url.searchParams.has('status')).toBe(false);
        expect(url.searchParams.has('includeArchived')).toBe(false);
        return jsonResponse(
          page([
            { ...listItem(devId, 'Draft Project'), status: 'Draft' },
            { ...listItem(otherId, 'Completed Project'), status: 'Completed' },
          ]),
        );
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
    expect(await screen.findByText(/held-out evaluation guard configuration is invalid/)).toBeInTheDocument();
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
        return jsonResponse(response(otherId, { results: [], eligibleCount: 0, status: 'noEligibleCandidates' }));
      },
    });
    renderApp(`/compare?projectId=${devId}`);
    await userEvent.click(await screen.findByRole('button', { name: 'Run matching' }));
    expect(await screen.findByText('Running baseline matching…')).toBeInTheDocument();

    // Change project while the first request is still in flight, then let the late response arrive.
    await chooseProject(/Other Dev/);
    release(jsonResponse(response(devId)));
    await waitFor(() => expect(matchCalls(fetchMock)).toHaveLength(1));
    await new Promise((r) => setTimeout(r, 20));
    expect(screen.queryByRole('link', { name: 'Avery Example' })).not.toBeInTheDocument();
    expect(screen.queryByText('Running baseline matching…')).not.toBeInTheDocument();
    expect(screen.getByText(/Nothing runs automatically/)).toBeInTheDocument();

    // A completed result is cleared when topK changes.
    await userEvent.click(screen.getByRole('button', { name: 'Run matching' }));
    expect(await screen.findByText(/No eligible candidates/)).toBeInTheDocument();
    await userEvent.selectOptions(screen.getByLabelText('Show top'), '10');
    expect(screen.queryByText(/No eligible candidates/)).not.toBeInTheDocument();
  });
});
