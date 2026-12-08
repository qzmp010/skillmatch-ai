import { screen, within } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';
import { renderApp } from './test/renderApp';
import { healthFixture, jsonResponse } from './test/healthFixtures';

describe('App shell', () => {
  it('shows the persistent synthetic/advisory notice', () => {
    vi.stubGlobal('fetch', vi.fn(() => Promise.resolve(jsonResponse(healthFixture()))));
    renderApp('/employees');

    expect(screen.getByRole('note')).toHaveTextContent('Synthetic demo — advisory recommendations only.');
  });

  it('renders the main navigation links', () => {
    vi.stubGlobal('fetch', vi.fn(() => Promise.resolve(jsonResponse(healthFixture()))));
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
