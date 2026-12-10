import { screen } from '@testing-library/react';
import { describe, expect, it, vi } from 'vitest';
import { renderApp } from '../test/renderApp';
import { healthFixture, jsonResponse } from '../test/healthFixtures';

describe('StatusPage', () => {
  it('requests /api/health and states plainly that the application is ready', async () => {
    const fetchMock = vi.fn(() => Promise.resolve(jsonResponse(healthFixture())));
    vi.stubGlobal('fetch', fetchMock);
    renderApp('/status');

    expect(await screen.findByTestId('overall-status')).toHaveTextContent('Ready');
    expect(fetchMock).toHaveBeenCalledWith('/api/health', expect.anything());
    expect(screen.getByRole('heading', { level: 1, name: 'System status' })).toBeInTheDocument();
    expect(screen.getByText(/^embeddinggemma:latest \(pinned version, 768 dimensions\)\. Model checked when the service started/)).toBeInTheDocument();
    expect(screen.getByText('Not configured. Skill extraction suggestions are unavailable; everything else works.')).toBeInTheDocument();
    expect(screen.getByText(/Checks run when this page opens and when you select Refresh/)).toBeInTheDocument();
  });

  it('never claims a configured Claude key was validated', async () => {
    vi.stubGlobal('fetch', vi.fn(() => Promise.resolve(jsonResponse(healthFixture({ claude: { configured: true, model: 'claude-haiku-5-5' } })))));
    renderApp('/status');

    expect(await screen.findByText('An API key is configured for claude-haiku-5-5. It has not been tested here; no request was made.')).toBeInTheDocument();
    expect(screen.getByText('Optional')).toBeInTheDocument();
  });

  it('shows a partly available state with text, not color only, when local AI is unreachable', async () => {
    const report = healthFixture({
      status: 'degraded',
      ollama: { ...healthFixture().ollama, reachable: false, modelInstalled: false, digestMatches: false, errorCategory: 'HttpRequestException' },
    });
    vi.stubGlobal('fetch', vi.fn(() => Promise.resolve(jsonResponse(report))));
    renderApp('/status');

    expect(await screen.findByTestId('overall-status')).toHaveTextContent('Partly available');
    expect(screen.getByText('The local AI service (Ollama) cannot be reached.')).toBeInTheDocument();
    expect(screen.getByText('Limited')).toBeInTheDocument();
    expect(document.body.textContent).not.toContain('HttpRequestException');
  });

  it('renders the 503 body when the database is unreachable', async () => {
    const report = healthFixture({
      status: 'unhealthy',
      database: { reachable: false, vectorExtensionVersion: null, vectorExtensionInstalled: false, pendingMigrations: null, errorCategory: 'NpgsqlException' },
    });
    vi.stubGlobal('fetch', vi.fn(() => Promise.resolve(jsonResponse(report, 503))));
    renderApp('/status');

    expect(await screen.findByTestId('overall-status')).toHaveTextContent('Not available');
    expect(screen.getByText('The database cannot be reached.')).toBeInTheDocument();
    expect(document.body.textContent).not.toContain('NpgsqlException');
  });

  it('shows a friendly error with retry when the service is down', async () => {
    vi.stubGlobal('fetch', vi.fn(() => Promise.resolve(new Response('Bad Gateway', { status: 502 }))));
    renderApp('/status');

    expect(await screen.findByText(/The application service isn’t responding/)).toBeInTheDocument();
    expect(screen.getByRole('button', { name: 'Retry' })).toBeInTheDocument();
    expect(document.body.textContent).not.toMatch(/HTTP 502|127\.0\.0\.1/);
  });
});
