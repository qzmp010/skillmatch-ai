import { screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
import { mockApi, page, problem } from '../../test/apiMock';
import { jsonResponse } from '../../test/healthFixtures';
import { renderApp } from '../../test/renderApp';

const project = {
  id: '22222222-2222-4222-8222-222222222222',
  name: 'Payments Ledger API',
  description: 'Fictional ledger.',
  minimumYears: 4,
  availabilityRequired: true,
  status: 'Active',
  startDate: '2027-01-04',
  endDate: null,
  skills: [
    { skillId: 'a', skillName: 'Java', kind: 'Required', notes: null },
    { skillId: 'b', skillName: 'Apache Kafka', kind: 'Preferred', notes: null },
  ],
  archivedAt: null,
  createdAt: '2026-12-08T00:00:00Z',
  updatedAt: '2026-12-08T00:00:00Z',
};

describe('Projects', () => {
  it('lists projects with requirements and filters by status', async () => {
    const fetchMock = mockApi({
      'GET /api/projects': () =>
        jsonResponse(page([{ ...project, requiredSkills: ['Java'], preferredSkills: ['Apache Kafka'] }])),
    });
    renderApp('/projects');
    expect(await screen.findByRole('link', { name: 'Payments Ledger API' })).toBeInTheDocument();
    expect(screen.getByText('Apache Kafka')).toBeInTheDocument();
    await userEvent.click(screen.getByLabelText('Status'));
    await userEvent.click(await screen.findByRole('option', { name: 'Draft' }));
    await waitFor(() => expect(fetchMock.mock.calls.some(([url]) => String(url).includes('status=Draft'))).toBe(true));
  });

  it('shows requirements on the detail page', async () => {
    mockApi({ [`GET /api/projects/${project.id}`]: () => jsonResponse(project) });
    renderApp(`/projects/${project.id}`);
    expect(await screen.findByRole('heading', { name: 'Payments Ledger API' })).toBeInTheDocument();
    expect(screen.getByText(/Yes \(only Available employees\)/)).toBeInTheDocument();
    expect(screen.getByText('Java')).toBeInTheDocument();
  });

  it('rejects an end date before the start date and warns about no required skills', async () => {
    mockApi({});
    renderApp('/projects/new');
    expect(await screen.findByText(/No required skills: this is valid/)).toBeInTheDocument();
    await userEvent.type(screen.getByLabelText(/Start date/), '2027-06-01');
    await userEvent.type(screen.getByLabelText(/End date/), '2027-05-01');
    expect(screen.getByText('End date must be on or after the start date.')).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Create project' })).toBeDisabled();
  });

  it('sends availability and minimum experience and shows server errors', async () => {
    const fetchMock = mockApi({ 'POST /api/projects': () => problem(400, 'Invalid', { minimumYears: ['Must be at most 40.'] }) });
    renderApp('/projects/new');
    await userEvent.type(await screen.findByLabelText(/Project name/), 'New project');
    await userEvent.type(screen.getByLabelText(/^Description/), 'Something fictional');
    await userEvent.type(screen.getByLabelText(/Minimum total years/), '41');
    await userEvent.click(screen.getByLabelText('Availability required'));
    await userEvent.click(screen.getByRole('button', { name: 'Create project' }));
    expect(await screen.findByText('Must be at most 40.')).toBeInTheDocument();
    const post = fetchMock.mock.calls.find(([, init]) => init?.method === 'POST');
    const body = JSON.parse(String(post?.[1]?.body));
    expect(body).toMatchObject({ minimumYears: 41, availabilityRequired: true, status: 'Draft', skills: [] });
  });
});
