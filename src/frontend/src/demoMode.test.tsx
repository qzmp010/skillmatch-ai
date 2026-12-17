import { screen } from '@testing-library/react';
import { afterEach, describe, expect, it, vi } from 'vitest';
import { mockApi, page, sampleEmployee } from './test/apiMock';
import { jsonResponse } from './test/healthFixtures';
import { renderApp } from './test/renderApp';

const NOTICE = 'You’re viewing an online demo, so editing is turned off.';
const project = {
  id: '22222222-2222-4222-8222-222222222222',
  name: 'Payments Ledger API',
  description: 'Fictional ledger.',
  minimumYears: 4,
  availabilityRequired: true,
  status: 'Active',
  startDate: null,
  endDate: null,
  skills: [],
  archivedAt: null,
  createdAt: '2026-12-08T00:00:00Z',
  updatedAt: '2026-12-08T00:00:00Z',
};

const pages = [
  { list: '/employees', heading: 'Employees', add: 'Add employee', id: sampleEmployee.id, name: sampleEmployee.displayName },
  { list: '/projects', heading: 'Projects', add: 'Add project', id: project.id, name: project.name },
];

function mockRecords() {
  return mockApi({
    'GET /api/employees': () => jsonResponse(page([])),
    'GET /api/projects': () => jsonResponse(page([])),
    [`GET /api/employees/${sampleEmployee.id}`]: () => jsonResponse(sampleEmployee),
    [`GET /api/projects/${project.id}`]: () => jsonResponse(project),
  });
}

afterEach(() => {
  vi.unstubAllEnvs();
});

describe.each(pages)('Online demo: $heading', ({ list, heading, add, id, name }) => {
  it('hides the add button and says editing is off', async () => {
    vi.stubEnv('VITE_DEMO_MODE', 'true');
    mockRecords();
    renderApp(list);
    expect(await screen.findByRole('heading', { name: heading })).toBeInTheDocument();
    expect(screen.getByText(NOTICE)).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: add })).not.toBeInTheDocument();
  });

  it('hides Edit and Archive on the detail page', async () => {
    vi.stubEnv('VITE_DEMO_MODE', 'true');
    mockRecords();
    renderApp(`${list}/${id}`);
    expect(await screen.findByRole('heading', { name })).toBeInTheDocument();
    expect(screen.queryByRole('link', { name: 'Edit' })).not.toBeInTheDocument();
    expect(screen.queryByRole('button', { name: 'Archive' })).not.toBeInTheDocument();
  });

  it.each([`${list}/new`, `${list}/${id}/edit`])('redirects %s to the list', async (path) => {
    vi.stubEnv('VITE_DEMO_MODE', 'true');
    mockRecords();
    renderApp(path);
    expect(await screen.findByRole('heading', { name: heading })).toBeInTheDocument();
    expect(screen.queryByRole('button', { name: /^(Create|Save)/ })).not.toBeInTheDocument();
  });

  it.each([undefined, '', 'false'])('keeps every control when the flag is %j', async (flag) => {
    vi.stubEnv('VITE_DEMO_MODE', flag);
    mockRecords();
    const { unmount } = renderApp(list);
    expect(await screen.findByRole('link', { name: add })).toHaveAttribute('href', `${list}/new`);
    expect(screen.queryByText(NOTICE)).not.toBeInTheDocument();
    unmount();

    renderApp(`${list}/${id}`);
    expect(await screen.findByRole('link', { name: 'Edit' })).toHaveAttribute('href', `${list}/${id}/edit`);
    expect(screen.getByRole('button', { name: 'Archive' })).toBeInTheDocument();
  });
});
