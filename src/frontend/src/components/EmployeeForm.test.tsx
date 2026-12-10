import { screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { describe, expect, it } from 'vitest';
import { mockApi, problem, sampleEmployee } from '../test/apiMock';
import { jsonResponse } from '../test/healthFixtures';
import { renderApp } from '../test/renderApp';

describe('Employee form', () => {
  it('shows a live character counter and blocks over-limit text without truncating it', async () => {
    mockApi({});
    renderApp('/employees/new');
    const summary = await screen.findByLabelText('Summary');
    await userEvent.click(summary);
    await userEvent.paste('x'.repeat(1001));
    expect(summary).toHaveValue('x'.repeat(1001));
    expect(screen.getByText('1001 / 1000')).toBeInTheDocument();
    expect(screen.getByText(/Too long by 1 characters/)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Create employee' })).toBeDisabled();
  });

  it('maps server validation errors onto fields', async () => {
    const fetchMock = mockApi({
      'POST /api/employees': () =>
        problem(400, 'One or more fields are invalid.', {
          displayName: ['This field is required.'],
          totalYears: ['Must be at most 60.'],
        }),
    });
    renderApp('/employees/new');
    await userEvent.type(await screen.findByLabelText(/Total years/), '61');
    await userEvent.click(screen.getByRole('button', { name: 'Create employee' }));
    expect(await screen.findByText('Please correct the highlighted fields.')).toBeInTheDocument();
    expect(screen.getByText('This field is required.')).toBeInTheDocument();
    expect(screen.getByText('Must be at most 60.')).toBeInTheDocument();
    const post = fetchMock.mock.calls.find(([, init]) => init?.method === 'POST');
    const body = JSON.parse(String(post?.[1]?.body));
    expect(body.totalYears).toBe(61);
    expect(body.skills).toEqual([]);
  });

  it('creates an employee and navigates to the profile', async () => {
    mockApi({
      'POST /api/employees': () => jsonResponse(sampleEmployee, 201),
      [`GET /api/employees/${sampleEmployee.id}`]: () => jsonResponse(sampleEmployee),
    });
    renderApp('/employees/new');
    await userEvent.type(await screen.findByLabelText(/Display name/), 'Rowan Ashgrove');
    await userEvent.type(screen.getByLabelText(/^Title/), 'Engineer');
    await userEvent.click(screen.getByRole('button', { name: 'Create employee' }));
    expect(await screen.findByText('Employee created.')).toBeInTheDocument();
    await waitFor(() => expect(screen.getByRole('heading', { name: 'Rowan Ashgrove' })).toBeInTheDocument());
  });

  it('edits an existing employee with its current values', async () => {
    const fetchMock = mockApi({
      [`GET /api/employees/${sampleEmployee.id}`]: () => jsonResponse(sampleEmployee),
      [`PUT /api/employees/${sampleEmployee.id}`]: () => jsonResponse(sampleEmployee),
    });
    renderApp(`/employees/${sampleEmployee.id}/edit`);
    expect(await screen.findByLabelText(/Display name/)).toHaveValue('Rowan Ashgrove');
    expect(screen.getByText('Java')).toBeInTheDocument();
    await userEvent.click(screen.getByRole('button', { name: 'Save changes' }));
    await waitFor(() => expect(fetchMock.mock.calls.some(([, init]) => init?.method === 'PUT')).toBe(true));
    const put = fetchMock.mock.calls.find(([, init]) => init?.method === 'PUT');
    const body = JSON.parse(String(put?.[1]?.body));
    expect(body.skills).toEqual([{ skillId: sampleEmployee.skills[0]?.skillId, proficiency: 4, years: 9, evidence: null, source: 'manual' }]);
    expect(body.certifications).toEqual([{ name: 'Synthetic Cert', issuer: 'Issuer', year: 2021 }]);
  });
});
