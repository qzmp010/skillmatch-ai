import type { HealthReport } from '../api/health';

/** TEST-ONLY fixture shaped like the real /api/health response. Not real measurements. */
export function healthFixture(overrides: Partial<HealthReport> = {}): HealthReport {
  return {
    status: 'ok',
    checkedAt: '2026-12-08T00:00:00Z',
    database: {
      reachable: true,
      vectorExtensionVersion: '0.8.7',
      vectorExtensionInstalled: true,
      pendingMigrations: 0,
      errorCategory: null,
    },
    ollama: {
      reachable: true,
      model: 'embeddinggemma:latest',
      modelInstalled: true,
      expectedDigest: 'sha256:test',
      actualDigest: 'sha256:test',
      digestMatches: true,
      errorCategory: null,
    },
    embeddingVerification: {
      status: 'ok',
      model: 'embeddinggemma:latest',
      expectedDimensions: 768,
      dimensions: 768,
      verifiedAt: '2026-12-08T00:00:00Z',
      errorCategory: null,
    },
    claude: { configured: false, model: null },
    ...overrides,
  };
}

/** TEST-ONLY fetch mock returning a JSON response. */
export function jsonResponse(body: unknown, status = 200): Response {
  return new Response(JSON.stringify(body), { status, headers: { 'Content-Type': 'application/json' } });
}
