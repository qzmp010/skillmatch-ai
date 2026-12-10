import { screen, within } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import { renderApp } from './test/renderApp';
import { healthFixture, jsonResponse } from './test/healthFixtures';
import { mockApi, page } from './test/apiMock';

const NOTICE = 'Synthetic demo — advisory recommendations only. Fictional data; no hiring, staffing or other personnel decisions.';

describe('App shell', () => {
  it('shows the synthetic/advisory notice once, in the shared footer and not in the header', async () => {
    mockApi({ 'GET /api/employees': () => jsonResponse(page([])), 'GET /api/health': () => jsonResponse(healthFixture()) });
    renderApp('/employees');

    const footer = await screen.findByRole('contentinfo');
    expect(footer).toHaveTextContent(NOTICE);
    expect(screen.getAllByText(NOTICE)).toHaveLength(1);
    expect(within(screen.getByRole('banner')).queryByText(/Synthetic demo/)).not.toBeInTheDocument();
    expect(screen.queryByRole('note')).not.toBeInTheDocument();
    // Navigation is the first element of the application shell.
    expect(screen.getByRole('banner').parentElement?.firstElementChild).toBe(screen.getByRole('banner'));
  });

  it('renders the main navigation links in sentence case', () => {
    mockApi({ 'GET /api/employees': () => jsonResponse(page([])) });
    renderApp('/employees');

    const nav = screen.getByRole('navigation', { name: 'Main navigation' });
    expect(within(nav).getAllByRole('link').map((a) => a.textContent)).toEqual(['Employees', 'Projects', 'Compare matches', 'Evaluation', 'System status']);
  });

  it('shows a plain not-found page with a way back, and keeps the footer', async () => {
    renderApp('/no-such-page');

    expect(await screen.findByRole('heading', { name: 'Page not found' })).toBeInTheDocument();
    expect(screen.getByRole('link', { name: 'Go to Employees' })).toHaveAttribute('href', '/employees');
    expect(screen.queryByText(/Not implemented|milestone/i)).not.toBeInTheDocument();
    expect(screen.getByRole('contentinfo')).toHaveTextContent(NOTICE);
  });
});
