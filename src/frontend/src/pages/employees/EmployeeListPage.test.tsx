import { screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
import { mockApi, page, problem, sampleEmployee } from '../../test/apiMock';
import { jsonResponse } from '../../test/healthFixtures';
import { renderApp } from '../../test/renderApp';

const listItem = { ...sampleEmployee, skills: ['Java', 'Kafka'] };

describe('Employee directory', () => {
  it('shows a loading state and then the employees table', async () => {
    mockApi({ 'GET /api/employees': () => jsonResponse(page([listItem])) });
    renderApp('/employees');
    expect(await screen.findByText('Loading employees…')).toBeInTheDocument();
    expect(await screen.findByRole('link', { name: 'Rowan Ashgrove' })).toHaveAttribute('href', `/employees/${sampleEmployee.id}`);
    expect(screen.getByRole('columnheader', { name: 'Availability' })).toBeInTheDocument();
    expect(screen.getByText('Java, Kafka')).toBeInTheDocument();
  });

  it('shows an empty state', async () => {
    mockApi({ 'GET /api/employees': () => jsonResponse(page([])) });
    renderApp('/employees');
    expect(await screen.findByText(/No employees yet/)).toBeInTheDocument();
  });

  it('shows an error with retry', async () => {
    let calls = 0;
    mockApi({
      'GET /api/employees': () => {
        calls += 1;
        return calls === 1 ? problem(500, 'Server error') : jsonResponse(page([listItem]));
      },
    });
    renderApp('/employees');
    expect(await screen.findByText(/Could not load employees/)).toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'Retry' }));
    expect(await screen.findByRole('link', { name: 'Rowan Ashgrove' })).toBeInTheDocument();
  });

  it('sends search and availability filters to the API', async () => {
    const fetchMock = mockApi({ 'GET /api/employees': () => jsonResponse(page([listItem])) });
    renderApp('/employees');
    await screen.findByRole('link', { name: 'Rowan Ashgrove' });
    await userEvent.type(screen.getByLabelText('Search name, title or skill'), 'js');
    await waitFor(() =>
      expect(fetchMock.mock.calls.some(([url]) => String(url).includes('q=js'))).toBe(true),
    );
    await userEvent.click(screen.getByLabelText('Availability'));
    await userEvent.click(await screen.findByRole('option', { name: 'Partial' }));
    await waitFor(() =>
      expect(fetchMock.mock.calls.some(([url]) => String(url).includes('availability=Partial'))).toBe(true),
    );
  });
});
