import { screen, within } from '@testing-library/react';
import { describe, expect, it } from 'vitest';
import { renderApp } from './test/renderApp';
import { healthFixture, jsonResponse } from './test/healthFixtures';
import { mockApi, page } from './test/apiMock';

describe('App shell', () => {
  it('shows the persistent synthetic/advisory notice', () => {
    mockApi({ 'GET /api/employees': () => jsonResponse(page([])), 'GET /api/health': () => jsonResponse(healthFixture()) });
    renderApp('/employees');

    expect(screen.getByRole('note')).toHaveTextContent('Synthetic demo — advisory recommendations only.');
  });

  it('renders the main navigation links', () => {
    mockApi({ 'GET /api/employees': () => jsonResponse(page([])) });
    renderApp('/employees');

    const nav = screen.getByRole('navigation', { name: 'Main navigation' });
    for (const label of ['Employees', 'Projects', 'Compare Matches', 'Evaluation', 'System Status']) {
      expect(within(nav).getByRole('link', { name: label })).toBeInTheDocument();
    }
  });

  it('labels unimplemented screens honestly instead of showing sample data', () => {
    renderApp('/compare');

    expect(screen.getByRole('heading', { name: 'Compare Matches' })).toBeInTheDocument();
    expect(screen.getByText(/Not implemented yet/)).toBeInTheDocument();
  });
});
