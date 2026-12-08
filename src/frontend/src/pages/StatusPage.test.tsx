import { screen } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';
import { renderApp } from '../test/renderApp';
import { healthFixture, jsonResponse } from '../test/healthFixtures';

describe('StatusPage', () => {
  it('requests /api/health through the proxy path and shows an ok report', async () => {
    const fetchMock = vi.fn(() => Promise.resolve(jsonResponse(healthFixture())));
    vi.stubGlobal('fetch', fetchMock);
    renderApp('/status');

    expect(await screen.findByTestId('overall-status')).toHaveTextContent('ok');
    expect(fetchMock).toHaveBeenCalledWith('/api/health', expect.anything());
    expect(screen.getByText(/768 dimensions/)).toBeInTheDocument();
    expect(screen.getByText('Not configured (no call made)')).toBeInTheDocument();
  });

  it('shows degraded state with text, not color only', async () => {
    const report = healthFixture({
      status: 'degraded',
      ollama: { ...healthFixture().ollama, reachable: false, modelInstalled: false, digestMatches: false, errorCategory: 'HttpRequestException' },
    });
    vi.stubGlobal('fetch', vi.fn(() => Promise.resolve(jsonResponse(report))));
    renderApp('/status');

    expect(await screen.findByTestId('overall-status')).toHaveTextContent('degraded');
    expect(screen.getByText('Unreachable (HttpRequestException)')).toBeInTheDocument();
    expect(screen.getAllByText('Warning').length).toBeGreaterThan(0);
  });

  it('renders the 503 body when the database is unreachable', async () => {
    const report = healthFixture({
      status: 'unhealthy',
      database: { reachable: false, vectorExtensionVersion: null, vectorExtensionInstalled: false, pendingMigrations: null, errorCategory: 'NpgsqlException' },
    });
    vi.stubGlobal('fetch', vi.fn(() => Promise.resolve(jsonResponse(report, 503))));
    renderApp('/status');

    expect(await screen.findByTestId('overall-status')).toHaveTextContent('unhealthy');
    expect(screen.getByText('Unreachable (NpgsqlException)')).toBeInTheDocument();
  });

  it('shows an error with retry when the backend is down', async () => {
    vi.stubGlobal('fetch', vi.fn(() => Promise.resolve(new Response('Bad Gateway', { status: 502 }))));
    renderApp('/status');

    expect(await screen.findByText(/Backend unreachable/)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Retry' })).toBeInTheDocument();
  });
});
