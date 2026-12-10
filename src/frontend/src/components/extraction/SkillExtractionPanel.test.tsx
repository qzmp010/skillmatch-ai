import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
import type { ExtractionResponse, Suggestion } from '../../api/extraction';
import { mockApi, problem, sampleEmployee, type Handler } from '../../test/apiMock';
import { jsonResponse } from '../../test/healthFixtures';
import { renderApp } from '../../test/renderApp';

// TEST-ONLY fixtures: synthetic text and scripted API responses. No real API or provider is involved.

const status = (configured = true) => ({
  configured,
  provider: 'anthropic',
  model: 'claude-haiku-5-5',
  promptVersion: 'extract-v1',
  maxSourceLength: 4000,
  maxSuggestions: 25,
  maxAttemptsPerHour: 20,
  attemptsInLastHour: 0,
  notice: 'Extraction sends only the selected source text to Anthropic. Use synthetic data only.',
});

const kubernetesId = 'dddddddd-dddd-4ddd-8ddd-dddddddddddd';
const terraformCloudId = 'eeeeeeee-eeee-4eee-8eee-eeeeeeeeeeee';

function suggestion(overrides: Partial<Suggestion>): Suggestion {
  return {
    id: 's1',
    name: 'Kubernetes',
    evidence: 'Ran Kubernetes clusters.',
    match: 'exact',
    canonicalSkillId: kubernetesId,
    canonicalName: 'Kubernetes',
    canonicalAliases: ['K8s'],
    possibleMatches: [],
    kind: null,
    ...overrides,
  };
}

function response(suggestions: Suggestion[], type: 'employee' | 'project' = 'employee'): ExtractionResponse {
  return {
    type,
    suggestions,
    warnings: [{ code: 'negatedEvidence', name: 'Ansible', message: 'The evidence negates the skill.' }],
    provider: 'anthropic',
    model: 'claude-haiku-5-5',
    promptVersion: 'extract-v1',
    sourceHash: 'sha256:test',
    usage: { inputTokens: 1500, outputTokens: 400, cacheReadInputTokens: 0, cacheCreationInputTokens: 0 },
    cost: { status: 'estimated', estimatedUsd: 0.00035, pricingModel: 'claude-haiku-5-5', pricingSource: 'test', pricingAsOf: '2026-12-08', note: 'Estimate.' },
    timing: { totalMs: 20, providerMs: 12 },
    providerRequestId: 'req_test',
  };
}

const experience = 'Synthetic fixture. Ran Kubernetes clusters. Wrote Terraform modules. Built Java services.';

function extractCalls(fetchMock: ReturnType<typeof mockApi>) {
  return fetchMock.mock.calls.filter(([url, init]) => String(url).includes('/api/ai/extract-skills') && init?.method === 'POST');
}

function writes(fetchMock: ReturnType<typeof mockApi>) {
  return fetchMock.mock.calls.filter(([url, init]) => init?.method !== undefined && init.method !== 'GET' && !String(url).includes('/api/ai/'));
}

async function typeExperience(text: string) {
  const field = screen.getByLabelText('Experience (free text)');
  await userEvent.clear(field);
  await userEvent.click(field);
  await userEvent.paste(text);
}

function card(name: string) {
  return screen.getByRole('listitem', { name: `Suggestion ${name}` });
}

describe('AI skill extraction (employee)', () => {
  it('never extracts on render, typing or opening an existing employee', async () => {
    const fetchMock = mockApi({
      'GET /api/ai/status': () => jsonResponse(status()),
      [`GET /api/employees/${sampleEmployee.id}`]: () => jsonResponse(sampleEmployee),
    });
    renderApp(`/employees/${sampleEmployee.id}/edit`);
    expect(await screen.findByLabelText(/Display name/)).toHaveValue('Rowan Ashgrove');
    await typeExperience(experience);
    await waitFor(() => expect(screen.getByRole('button', { name: 'Extract skills' })).toBeEnabled());
    expect(extractCalls(fetchMock)).toHaveLength(0);
    expect(screen.getByText(/sends only the Experience \(free text\) text to Anthropic/)).toBeInTheDocument();
  });

  it('is unavailable without configuration, and manual editing still works', async () => {
    mockApi({ 'GET /api/ai/status': () => jsonResponse(status(false)) });
    renderApp('/employees/new');
    expect(await screen.findByText('AI extraction is not configured on the server. Add skills manually.')).toBeInTheDocument();
    await typeExperience(experience);
    expect(screen.getByRole('button', { name: 'Extract skills' })).toBeDisabled();
    expect(screen.getByRole('combobox', { name: 'Add skill' })).toBeEnabled();
  });

  it('sends only the experience text and accepts a suggestion into the form without saving', async () => {
    let createdBody: Record<string, unknown> | undefined;
    const fetchMock = mockApi({
      'GET /api/ai/status': () => jsonResponse(status()),
      'POST /api/ai/extract-skills': () => jsonResponse(response([suggestion({})])),
      'POST /api/employees': (_, init) => {
        createdBody = JSON.parse(String(init?.body)) as Record<string, unknown>;
        return jsonResponse(sampleEmployee, 201);
      },
      [`GET /api/employees/${sampleEmployee.id}`]: () => jsonResponse(sampleEmployee),
    });
    renderApp('/employees/new');
    await userEvent.type(screen.getByLabelText(/Display name/), 'Fixture Person');
    await userEvent.type(screen.getByLabelText(/^Title/), 'Engineer');
    await typeExperience(experience);
    await waitFor(() => expect(screen.getByRole('button', { name: 'Extract skills' })).toBeEnabled());
    await userEvent.click(screen.getByRole('button', { name: 'Extract skills' }));

    expect(await screen.findByText('Evidence: “Ran Kubernetes clusters.”')).toBeInTheDocument();
    expect(JSON.parse(String(extractCalls(fetchMock)[0]?.[1]?.body))).toEqual({ type: 'employee', text: experience });
    expect(screen.getByText(/1 suggestion was dropped/)).toBeInTheDocument();
    expect(screen.getByText(/estimated cost ≈ \$0\.000350 \(estimate, not Anthropic billing\)/)).toBeInTheDocument();

    await userEvent.click(within(card('Kubernetes')).getByRole('button', { name: 'Accept' }));
    expect(within(card('Kubernetes')).getByText('Added to form — not saved yet')).toBeInTheDocument();
    expect(screen.getByText('AI-confirmed · not saved yet')).toBeInTheDocument();
    expect(screen.getByLabelText('Evidence (verified excerpt, read-only)')).toHaveValue('Ran Kubernetes clusters.');
    expect(writes(fetchMock)).toHaveLength(0); // nothing persisted before Save

    await userEvent.click(screen.getByRole('button', { name: 'Create employee' }));
    await waitFor(() => expect(createdBody).toBeDefined());
    expect(createdBody?.['skills']).toEqual([{ skillId: kubernetesId, proficiency: null, years: null, evidence: 'Ran Kubernetes clusters.', source: 'ai_confirmed' }]);
  });

  it('keeps existing skills, rejects individually and never replaces an existing row', async () => {
    const fetchMock = mockApi({
      'GET /api/ai/status': () => jsonResponse(status()),
      [`GET /api/employees/${sampleEmployee.id}`]: () => jsonResponse({ ...sampleEmployee, experienceText: 'Built Java services. Ran Kubernetes clusters.' }),
      'POST /api/ai/extract-skills': () =>
        jsonResponse(
          response([
            suggestion({ id: 's1', name: 'Java', evidence: 'Built Java services.', canonicalSkillId: sampleEmployee.skills[0]!.skillId, canonicalName: 'Java', canonicalAliases: [] }),
            suggestion({ id: 's2' }),
          ]),
        ),
      [`PUT /api/employees/${sampleEmployee.id}`]: () => jsonResponse(sampleEmployee),
    });
    renderApp(`/employees/${sampleEmployee.id}/edit`);
    await waitFor(() => expect(screen.getByRole('button', { name: 'Extract skills' })).toBeEnabled());
    await userEvent.click(screen.getByRole('button', { name: 'Extract skills' }));
    expect(await screen.findByText(/Java is already in this form/)).toBeInTheDocument();
    expect(within(card('Java')).getByRole('button', { name: 'Accept' })).toBeDisabled();
    await userEvent.click(within(card('Kubernetes')).getByRole('button', { name: 'Reject' }));
    expect(screen.queryByRole('listitem', { name: 'Suggestion Kubernetes' })).not.toBeInTheDocument();

    await userEvent.click(screen.getByRole('button', { name: 'Save changes' }));
    await waitFor(() => expect(writes(fetchMock)).toHaveLength(1));
    const body = JSON.parse(String(writes(fetchMock)[0]?.[1]?.body)) as { skills: unknown[] };
    expect(body.skills).toEqual([{ skillId: sampleEmployee.skills[0]!.skillId, proficiency: 4, years: 9, evidence: null, source: 'manual' }]);
  });

  it('does not let an edited skill choice keep evidence that does not name it', async () => {
    mockApi({
      'GET /api/ai/status': () => jsonResponse(status()),
      'POST /api/ai/extract-skills': () =>
        jsonResponse(
          response([
            suggestion({
              id: 's1',
              name: 'Terraform',
              evidence: 'Wrote Terraform modules.',
              match: 'unknown',
              canonicalSkillId: null,
              canonicalName: null,
              canonicalAliases: [],
              possibleMatches: [{ id: terraformCloudId, canonicalName: 'Terraform Cloud', category: null, aliases: [] }],
            }),
          ]),
        ),
    });
    renderApp('/employees/new');
    await typeExperience(experience);
    await waitFor(() => expect(screen.getByRole('button', { name: 'Extract skills' })).toBeEnabled());
    await userEvent.click(screen.getByRole('button', { name: 'Extract skills' }));
    expect(await screen.findByText(/is not in the skill catalog/)).toBeInTheDocument();
    expect(within(card('Terraform')).getByRole('button', { name: 'Accept' })).toBeDisabled();
    expect(screen.getByText('Possible catalog matches (not equivalent):')).toBeInTheDocument();

    await userEvent.click(screen.getByRole('button', { name: 'Use Terraform Cloud' }));
    expect(await screen.findByText(/The evidence does not name Terraform Cloud/)).toBeInTheDocument();
    expect(within(card('Terraform')).getByRole('button', { name: 'Accept' })).toBeDisabled();
  });

  it('creates a catalog skill only after a separate explicit confirmation', async () => {
    const newId = 'ffffffff-ffff-4fff-8fff-ffffffffffff';
    const fetchMock = mockApi({
      'GET /api/ai/status': () => jsonResponse(status()),
      'POST /api/ai/extract-skills': () =>
        jsonResponse(response([suggestion({ id: 's1', name: 'Terraform', evidence: 'Wrote Terraform modules.', match: 'unknown', canonicalSkillId: null, canonicalName: null, canonicalAliases: [] })])),
      'POST /api/skills': () => jsonResponse({ id: newId, canonicalName: 'Terraform', category: null, aliases: [] }, 201),
    });
    renderApp('/employees/new');
    await typeExperience(experience);
    await waitFor(() => expect(screen.getByRole('button', { name: 'Extract skills' })).toBeEnabled());
    await userEvent.click(screen.getByRole('button', { name: 'Extract skills' }));
    await userEvent.click(await screen.findByRole('button', { name: 'Create catalog skill “Terraform”…' }));
    const dialog = await screen.findByRole('dialog', { name: 'Create a catalog skill?' });
    expect(within(dialog).getByText(/saved right away, separately from this form/)).toBeInTheDocument();
    expect(writes(fetchMock)).toHaveLength(0); // nothing created yet

    await userEvent.click(within(dialog).getByRole('button', { name: 'Create catalog skill' }));
    await waitFor(() => expect(writes(fetchMock)).toHaveLength(1));
    await waitFor(() => expect(screen.queryByRole('dialog')).not.toBeInTheDocument());
    expect(await screen.findByText('Your choice: Terraform')).toBeInTheDocument();
    const accept = within(card('Terraform')).getByRole('button', { name: 'Accept' });
    expect(accept).toBeEnabled();
    await userEvent.click(accept);
    expect(screen.getByText('AI-confirmed · not saved yet')).toBeInTheDocument();
    expect(writes(fetchMock)).toHaveLength(1); // still only the explicit catalog write; the employee is not saved
  });

  it('marks pending suggestions stale when the source text changes', async () => {
    mockApi({
      'GET /api/ai/status': () => jsonResponse(status()),
      'POST /api/ai/extract-skills': () => jsonResponse(response([suggestion({})])),
    });
    renderApp('/employees/new');
    await typeExperience(experience);
    await waitFor(() => expect(screen.getByRole('button', { name: 'Extract skills' })).toBeEnabled());
    await userEvent.click(screen.getByRole('button', { name: 'Extract skills' }));
    await screen.findByText('Evidence: “Ran Kubernetes clusters.”');
    await userEvent.type(screen.getByLabelText('Experience (free text)'), ' More.');
    expect(screen.getByText(/These suggestions are stale and cannot be accepted/)).toBeInTheDocument();
    expect(within(card('Kubernetes')).getByRole('button', { name: 'Accept' })).toBeDisabled();
  });

  it('blocks saving an accepted but unsaved suggestion whose evidence left the text until it is resolved', async () => {
    const fetchMock = mockApi({
      'GET /api/ai/status': () => jsonResponse(status()),
      'POST /api/ai/extract-skills': () => jsonResponse(response([suggestion({})])),
      'POST /api/employees': () => jsonResponse(sampleEmployee, 201),
      [`GET /api/employees/${sampleEmployee.id}`]: () => jsonResponse(sampleEmployee),
    });
    renderApp('/employees/new');
    await userEvent.type(screen.getByLabelText(/Display name/), 'Fixture Person');
    await userEvent.type(screen.getByLabelText(/^Title/), 'Engineer');
    await typeExperience(experience);
    await waitFor(() => expect(screen.getByRole('button', { name: 'Extract skills' })).toBeEnabled());
    await userEvent.click(screen.getByRole('button', { name: 'Extract skills' }));
    await userEvent.click(within(await screen.findByRole('listitem', { name: 'Suggestion Kubernetes' })).getByRole('button', { name: 'Accept' }));

    await typeExperience('Synthetic fixture. Built Java services.'); // evidence removed
    expect(await screen.findByText(/no longer in the Experience text\. Before saving, remove it, re-run extraction to get valid evidence, or convert to manual/)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Create employee' })).toBeDisabled();

    expect(screen.queryByRole('button', { name: 'Make manual (edit evidence)' })).not.toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'Convert to manual (clears evidence)' }));
    expect(screen.getByRole('button', { name: 'Create employee' })).toBeEnabled();
    await userEvent.click(screen.getByRole('button', { name: 'Create employee' }));
    await waitFor(() => expect(writes(fetchMock)).toHaveLength(1));
    const body = JSON.parse(String(writes(fetchMock)[0]?.[1]?.body)) as { skills: { source: string; evidence: string | null }[] };
    expect(body.skills[0]).toMatchObject({ source: 'manual', evidence: null }); // invalid AI evidence is cleared, never kept
  });

  it('applies the same rule to previously saved AI-confirmed skills, and a new extraction can refresh their evidence', async () => {
    const saved = {
      ...sampleEmployee,
      experienceText: 'Synthetic fixture. Ran Kubernetes clusters.',
      skills: [{ skillId: kubernetesId, skillName: 'Kubernetes', proficiency: null, years: null, evidence: 'Ran Kubernetes clusters.', source: 'ai_confirmed' }],
    };
    const fetchMock = mockApi({
      'GET /api/ai/status': () => jsonResponse(status()),
      [`GET /api/employees/${saved.id}`]: () => jsonResponse(saved),
      'POST /api/ai/extract-skills': () => jsonResponse(response([suggestion({ evidence: 'Operated Kubernetes in production.' })])),
      [`PUT /api/employees/${saved.id}`]: () => jsonResponse(saved),
    });
    renderApp(`/employees/${saved.id}/edit`);
    expect(await screen.findByText('AI-confirmed')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Save changes' })).toBeEnabled();

    await typeExperience('Synthetic fixture. Operated Kubernetes in production.');
    expect(await screen.findByText(/cannot stay AI-confirmed/)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Save changes' })).toBeDisabled(); // explicit reconfirmation alone is not offered

    await waitFor(() => expect(screen.getByRole('button', { name: 'Extract skills' })).toBeEnabled());
    await userEvent.click(screen.getByRole('button', { name: 'Extract skills' }));
    await userEvent.click(within(await screen.findByRole('listitem', { name: 'Suggestion Kubernetes' })).getByRole('button', { name: 'Accept' }));
    expect(screen.queryByText(/cannot stay AI-confirmed/)).not.toBeInTheDocument();
    expect(screen.getByLabelText('Evidence (verified excerpt, read-only)')).toHaveValue('Operated Kubernetes in production.');

    await userEvent.click(screen.getByRole('button', { name: 'Save changes' }));
    await waitFor(() => expect(writes(fetchMock)).toHaveLength(1));
    const body = JSON.parse(String(writes(fetchMock)[0]?.[1]?.body)) as { skills: unknown[] };
    expect(body.skills).toEqual([{ skillId: kubernetesId, proficiency: null, years: null, evidence: 'Operated Kubernetes in production.', source: 'ai_confirmed' }]);
  });

  it('discards a cancelled request even if it answers later, and shows only the latest run', async () => {
    let resolveFirst: ((r: Response) => void) | undefined;
    let call = 0;
    const extract: Handler = () => {
      call++;
      if (call === 1) {
        return new Promise<Response>((resolve) => {
          resolveFirst = resolve; // ignores the abort signal: answers late
        });
      }
      return jsonResponse(response([suggestion({ id: 's9', name: 'Go', evidence: 'Built Java services.', canonicalSkillId: 'go-id', canonicalName: 'Go', canonicalAliases: [] })]));
    };
    mockApi({ 'GET /api/ai/status': () => jsonResponse(status()), 'POST /api/ai/extract-skills': extract });
    renderApp('/employees/new');
    await typeExperience(experience);
    await waitFor(() => expect(screen.getByRole('button', { name: 'Extract skills' })).toBeEnabled());
    await userEvent.click(screen.getByRole('button', { name: 'Extract skills' }));
    await userEvent.click(await screen.findByRole('button', { name: 'Cancel extraction' }));
    expect(screen.getByText(/Cancelled\. No suggestions were applied/)).toBeInTheDocument();

    await userEvent.click(screen.getByRole('button', { name: 'Extract skills' }));
    expect(await screen.findByRole('listitem', { name: 'Suggestion Go' })).toBeInTheDocument();
    resolveFirst?.(jsonResponse(response([suggestion({})])));
    await new Promise((r) => setTimeout(r, 20));
    expect(screen.queryByRole('listitem', { name: 'Suggestion Kubernetes' })).not.toBeInTheDocument();
  });

  it('shows sanitized errors with a user-triggered retry', async () => {
    let call = 0;
    const fetchMock = mockApi({
      'GET /api/ai/status': () => jsonResponse(status()),
      'POST /api/ai/extract-skills': () => {
        call++;
        return call === 1
          ? problem(502, 'The model declined this request. No suggestions; add skills manually or change the text.', undefined, {
              code: 'modelRefused',
              usage: { inputTokens: 900, outputTokens: 10, cacheReadInputTokens: 0, cacheCreationInputTokens: 0 },
              cost: { status: 'estimated', estimatedUsd: 0.000095, pricingModel: 'claude-haiku-5-5', pricingSource: 't', pricingAsOf: '2026-12-08', note: 'n' },
            })
          : jsonResponse(response([]));
      },
    });
    renderApp('/employees/new');
    await typeExperience(experience);
    await waitFor(() => expect(screen.getByRole('button', { name: 'Extract skills' })).toBeEnabled());
    await userEvent.click(screen.getByRole('button', { name: 'Extract skills' }));
    expect(await screen.findByText(/The model declined this request/)).toBeInTheDocument();
    expect(screen.getByText(/900 input \/ 10 output tokens/)).toBeInTheDocument();
    expect(extractCalls(fetchMock)).toHaveLength(1); // no automatic retry
    await userEvent.click(screen.getByRole('button', { name: 'Retry' }));
    expect(await screen.findByText('No supported skills were found in the text.')).toBeInTheDocument();
    expect(extractCalls(fetchMock)).toHaveLength(2);
  });
});

const project = {
  id: '22222222-2222-4222-8222-222222222222',
  name: 'Fixture Project',
  description: 'Fixture ledger project. Java is required. Kubernetes is a plus.',
  minimumYears: null,
  availabilityRequired: false,
  status: 'Active',
  startDate: null,
  endDate: null,
  skills: [{ skillId: 'java-id', skillName: 'Java', kind: 'Required', notes: null }],
  archivedAt: null,
  createdAt: '2026-12-08T00:00:00Z',
  updatedAt: '2026-12-08T00:00:00Z',
};

const options = (locked: string[]) => ({
  scoringVersion: 'scoring-v1',
  eligibilityVersion: 'eligibility-v1',
  defaultTopK: 5,
  maxTopK: 20,
  strategies: [],
  heldOutGuard: { enabled: true, status: 'valid', error: null, lockedProjectIds: locked },
  embedding: null,
});

describe('AI skill extraction (project)', () => {
  it('needs an explicit Accept of the (preselected) Required/Preferred choice and keeps the lists exclusive', async () => {
    const fetchMock = mockApi({
      'GET /api/ai/status': () => jsonResponse(status()),
      'GET /api/matches/options': () => jsonResponse(options([])),
      [`GET /api/projects/${project.id}`]: () => jsonResponse(project),
      'POST /api/ai/extract-skills': () =>
        jsonResponse(
          response(
            [
              suggestion({ id: 's1', name: 'Java', evidence: 'Java is required.', canonicalSkillId: 'java-id', canonicalName: 'Java', canonicalAliases: [], kind: 'required' }),
              suggestion({ id: 's2', evidence: 'Kubernetes is a plus.', kind: 'preferred' }),
            ],
            'project',
          ),
        ),
      [`PUT /api/projects/${project.id}`]: () => jsonResponse(project),
    });
    renderApp(`/projects/${project.id}/edit`);
    await waitFor(() => expect(screen.getByRole('button', { name: 'Extract skills' })).toBeEnabled());
    await userEvent.click(screen.getByRole('button', { name: 'Extract skills' }));
    expect(JSON.parse(String(extractCalls(fetchMock)[0]?.[1]?.body))).toEqual({ type: 'project', text: project.description, projectId: project.id });

    expect(await screen.findByText(/Java is already in this form as Required/)).toBeInTheDocument();
    const k8s = card('Kubernetes');
    expect(within(k8s).getByText(/preselected from the text.*The text says this skill is preferred/)).toBeInTheDocument();
    expect(within(k8s).getByRole('radio', { name: 'Preferred' })).toBeChecked();
    expect(screen.queryByText('AI-suggested · not saved yet')).not.toBeInTheDocument(); // preselection is not acceptance
    await userEvent.click(within(k8s).getByRole('button', { name: 'Accept' }));
    const preferred = screen.getByRole('region', { name: 'Preferred skills' });
    expect(within(preferred).getByText('Kubernetes')).toBeInTheDocument();
    expect(within(preferred).getByText('AI-suggested · not saved yet')).toBeInTheDocument();
    expect(writes(fetchMock)).toHaveLength(0);

    await userEvent.click(screen.getByRole('button', { name: 'Save changes' }));
    await waitFor(() => expect(writes(fetchMock)).toHaveLength(1));
    const body = JSON.parse(String(writes(fetchMock)[0]?.[1]?.body)) as { skills: unknown[] };
    expect(body.skills).toEqual([
      { skillId: 'java-id', kind: 'Required', notes: null },
      { skillId: kubernetesId, kind: 'Preferred', notes: null },
    ]);
  });

  it('blocks saving an accepted, unsaved project suggestion whose evidence left the description until it is removed or kept as manual', async () => {
    const fetchMock = mockApi({
      'GET /api/ai/status': () => jsonResponse(status()),
      'GET /api/matches/options': () => jsonResponse(options([])),
      [`GET /api/projects/${project.id}`]: () => jsonResponse(project),
      'POST /api/ai/extract-skills': () => jsonResponse(response([suggestion({ evidence: 'Kubernetes is a plus.', kind: 'preferred' })], 'project')),
      [`PUT /api/projects/${project.id}`]: () => jsonResponse(project),
    });
    renderApp(`/projects/${project.id}/edit`);
    await waitFor(() => expect(screen.getByRole('button', { name: 'Extract skills' })).toBeEnabled());
    await userEvent.click(screen.getByRole('button', { name: 'Extract skills' }));
    const k8s = await screen.findByRole('listitem', { name: 'Suggestion Kubernetes' });
    await userEvent.click(within(k8s).getByRole('radio', { name: 'Preferred' }));
    await userEvent.click(within(k8s).getByRole('button', { name: 'Accept' }));

    const description = screen.getByLabelText(/^Description/);
    await userEvent.clear(description);
    await userEvent.type(description, 'Fixture ledger project. Java is required.');
    expect(await screen.findByText(/evidence that is no longer in the description/)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Save changes' })).toBeDisabled();

    await userEvent.click(screen.getByText('Evidence no longer in description — keep as manual requirement (no AI evidence)'));
    expect(screen.getByRole('button', { name: 'Save changes' })).toBeEnabled();
    expect(screen.queryByText('AI-suggested · not saved yet')).not.toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'Save changes' }));
    await waitFor(() => expect(writes(fetchMock)).toHaveLength(1));
    const body = JSON.parse(String(writes(fetchMock)[0]?.[1]?.body)) as { skills: unknown[] };
    expect(body.skills).toEqual([
      { skillId: 'java-id', kind: 'Required', notes: null },
      { skillId: kubernetesId, kind: 'Preferred', notes: null },
    ]);
  });

  it('preselects validated required/preferred kinds, leaves unspecified unselected, allows overrides and never auto-accepts', async () => {
    const terraformId = 'ffffffff-ffff-4fff-8fff-ffffffffffff';
    const actionsId = '99999999-9999-4999-8999-999999999999';
    const described = { ...project, description: 'Fixture ledger project. Java is required. Kubernetes is a plus. Terraform is required. The team uses GitHub Actions.' };
    const fetchMock = mockApi({
      'GET /api/ai/status': () => jsonResponse(status()),
      'GET /api/matches/options': () => jsonResponse(options([])),
      [`GET /api/projects/${project.id}`]: () => jsonResponse(described),
      'POST /api/ai/extract-skills': () =>
        jsonResponse(
          response(
            [
              suggestion({ id: 's1', name: 'Java', evidence: 'Java is required.', canonicalSkillId: 'java-id', canonicalName: 'Java', canonicalAliases: [], kind: 'required' }),
              suggestion({ id: 's2', evidence: 'Kubernetes is a plus.', kind: 'preferred' }),
              suggestion({ id: 's3', name: 'Terraform', evidence: 'Terraform is required.', canonicalSkillId: terraformId, canonicalName: 'Terraform', canonicalAliases: [], kind: 'required' }),
              suggestion({ id: 's4', name: 'GitHub Actions', evidence: 'The team uses GitHub Actions.', canonicalSkillId: actionsId, canonicalName: 'GitHub Actions', canonicalAliases: [], kind: 'unspecified' }),
            ],
            'project',
          ),
        ),
      [`PUT /api/projects/${project.id}`]: () => jsonResponse(described),
    });
    renderApp(`/projects/${project.id}/edit`);
    await waitFor(() => expect(screen.getByRole('button', { name: 'Extract skills' })).toBeEnabled());
    await userEvent.click(screen.getByRole('button', { name: 'Extract skills' }));
    await screen.findByRole('listitem', { name: 'Suggestion GitHub Actions' });

    // Preselection only: nothing is added to the form or written yet.
    expect(screen.queryByText('AI-suggested · not saved yet')).not.toBeInTheDocument();
    expect(writes(fetchMock)).toHaveLength(0);

    // Duplicate: Java is already Required; its preselection does not make it acceptable.
    const java = card('Java');
    expect(within(java).getByRole('radio', { name: 'Required' })).toBeChecked();
    expect(within(java).getByRole('button', { name: 'Accept' })).toBeDisabled();

    // Required preselects Required.
    const terraform = card('Terraform');
    expect(within(terraform).getByRole('radio', { name: 'Required' })).toBeChecked();
    expect(within(terraform).getByRole('radio', { name: 'Preferred' })).not.toBeChecked();

    // Preferred preselects Preferred, and the person can override it before accepting.
    const k8s = card('Kubernetes');
    expect(within(k8s).getByRole('radio', { name: 'Preferred' })).toBeChecked();
    await userEvent.click(within(k8s).getByRole('radio', { name: 'Required' }));
    expect(within(k8s).getByRole('radio', { name: 'Required' })).toBeChecked();

    // Unspecified stays unselected and needs an explicit choice.
    const actions = card('GitHub Actions');
    expect(within(actions).getByText(/choose Required or Preferred before accepting/)).toBeInTheDocument();
    expect(within(actions).getByRole('radio', { name: 'Required' })).not.toBeChecked();
    expect(within(actions).getByRole('radio', { name: 'Preferred' })).not.toBeChecked();
    expect(within(actions).getByRole('button', { name: 'Accept' })).toBeDisabled();
    await userEvent.click(within(actions).getByRole('radio', { name: 'Preferred' }));
    expect(within(actions).getByRole('button', { name: 'Accept' })).toBeEnabled();

    // Accept uses the selected classification.
    await userEvent.click(within(k8s).getByRole('button', { name: 'Accept' }));
    await userEvent.click(within(terraform).getByRole('button', { name: 'Accept' }));
    await userEvent.click(within(actions).getByRole('button', { name: 'Accept' }));
    const required = screen.getByRole('region', { name: 'Required skills' });
    const preferred = screen.getByRole('region', { name: 'Preferred skills' });
    expect(within(required).getByText('Kubernetes')).toBeInTheDocument();
    expect(within(required).getByText('Terraform')).toBeInTheDocument();
    expect(within(preferred).getByText('GitHub Actions')).toBeInTheDocument();
    expect(within(preferred).queryByText('Kubernetes')).not.toBeInTheDocument();
    expect(writes(fetchMock)).toHaveLength(0); // accepting changes only the form

    await userEvent.click(screen.getByRole('button', { name: 'Save changes' }));
    await waitFor(() => expect(writes(fetchMock)).toHaveLength(1));
    const body = JSON.parse(String(writes(fetchMock)[0]?.[1]?.body)) as { skills: unknown[] };
    expect(body.skills).toHaveLength(4);
    expect(body.skills).toEqual(
      expect.arrayContaining([
        { skillId: 'java-id', kind: 'Required', notes: null },
        { skillId: kubernetesId, kind: 'Required', notes: null },
        { skillId: terraformId, kind: 'Required', notes: null },
        { skillId: actionsId, kind: 'Preferred', notes: null },
      ]),
    );
  });

  it('keeps a preselected suggestion unacceptable once stale and does not carry a preselection into a re-run', async () => {
    let call = 0;
    const fetchMock = mockApi({
      'GET /api/ai/status': () => jsonResponse(status()),
      'GET /api/matches/options': () => jsonResponse(options([])),
      [`GET /api/projects/${project.id}`]: () => jsonResponse(project),
      'POST /api/ai/extract-skills': () => {
        call++;
        return jsonResponse(response([suggestion({ evidence: 'Kubernetes is a plus.', kind: call === 1 ? 'preferred' : 'unspecified' })], 'project'));
      },
    });
    renderApp(`/projects/${project.id}/edit`);
    await waitFor(() => expect(screen.getByRole('button', { name: 'Extract skills' })).toBeEnabled());
    await userEvent.click(screen.getByRole('button', { name: 'Extract skills' }));
    const first = await screen.findByRole('listitem', { name: 'Suggestion Kubernetes' });
    expect(within(first).getByRole('radio', { name: 'Preferred' })).toBeChecked();
    expect(within(first).getByRole('button', { name: 'Accept' })).toBeEnabled();

    await userEvent.type(screen.getByLabelText(/^Description/), ' Edited.');
    expect(await screen.findByText(/These suggestions are stale and cannot be accepted/)).toBeInTheDocument();
    expect(within(card('Kubernetes')).getByRole('button', { name: 'Accept' })).toBeDisabled();

    await userEvent.click(screen.getByRole('button', { name: 'Re-run' }));
    await waitFor(() => expect(extractCalls(fetchMock)).toHaveLength(2));
    await waitFor(() => expect(within(card('Kubernetes')).getByText(/choose Required or Preferred before accepting/)).toBeInTheDocument());
    const rerun = card('Kubernetes');
    expect(within(rerun).getByRole('radio', { name: 'Preferred' })).not.toBeChecked();
    expect(within(rerun).getByRole('button', { name: 'Accept' })).toBeDisabled();
    expect(screen.queryByText('AI-suggested · not saved yet')).not.toBeInTheDocument();
    expect(writes(fetchMock)).toHaveLength(0);
  });

  it('is disabled for held-out projects and makes no extraction call', async () => {
    const fetchMock = mockApi({
      'GET /api/ai/status': () => jsonResponse(status()),
      'GET /api/matches/options': () => jsonResponse(options([project.id])),
      [`GET /api/projects/${project.id}`]: () => jsonResponse(project),
    });
    renderApp(`/projects/${project.id}/edit`);
    expect(await screen.findByText('Extraction is disabled for held-out test projects (evaluation integrity).')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Extract skills' })).toBeDisabled();
    expect(extractCalls(fetchMock)).toHaveLength(0);
  });
});
