import { screen, waitFor, within } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
import { mockApi, page, sampleEmployee } from '../../test/apiMock';
import { jsonResponse } from '../../test/healthFixtures';
import { renderApp } from '../../test/renderApp';

describe('Employee profile', () => {
  it('shows profile, skills and certifications', async () => {
    mockApi({ [`GET /api/employees/${sampleEmployee.id}`]: () => jsonResponse(sampleEmployee) });
    renderApp(`/employees/${sampleEmployee.id}`);
    expect(await screen.findByRole('heading', { name: 'Rowan Ashgrove' })).toBeInTheDocument();
    const skills = screen.getByRole('table', { name: 'Confirmed skills' });
    expect(within(skills).getByText('Java')).toBeInTheDocument();
    expect(within(skills).getByText('4 / 4')).toBeInTheDocument();
    expect(screen.getByText(/Synthetic Cert/)).toBeInTheDocument();
  });

  it('archives only after confirmation and returns to the list with feedback', async () => {
    let deleted = false;
    const fetchMock = mockApi({
      [`GET /api/employees/${sampleEmployee.id}`]: () => jsonResponse(sampleEmployee),
      [`DELETE /api/employees/${sampleEmployee.id}`]: () => {
        deleted = true;
        return new Response(null, { status: 204 });
      },
      'GET /api/employees': () => jsonResponse(page([])),
    });
    renderApp(`/employees/${sampleEmployee.id}`);
    await userEvent.click(await screen.findByRole('button', { name: 'Archive' }));
    const dialog = screen.getByRole('dialog', { name: 'Archive employee?' });
    await userEvent.click(within(dialog).getByRole('button', { name: 'Cancel' }));
    expect(deleted).toBe(false);

    await userEvent.click(screen.getByRole('button', { name: 'Archive' }));
    await userEvent.click(within(screen.getByRole('dialog')).getByRole('button', { name: 'Archive' }));
    await waitFor(() => expect(deleted).toBe(true));
    expect(await screen.findByText('Rowan Ashgrove was archived.')).toBeInTheDocument();
    expect(fetchMock.mock.calls.some(([url, init]) => String(url).endsWith(sampleEmployee.id) && init?.method === 'DELETE')).toBe(true);
  });

  it('shows not-found errors without raw exceptions', async () => {
    mockApi({});
    renderApp(`/employees/${sampleEmployee.id}`);
    expect(await screen.findByText(/Could not load this employee/)).toBeInTheDocument();
  });
});
