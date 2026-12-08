// Hand-written types for GET /api/health (ARCHITECTURE: hand-written TS types + small fetch wrapper).

export type HealthStatus = 'ok' | 'degraded' | 'unhealthy';

export interface DatabaseHealth {
  reachable: boolean;
  vectorExtensionVersion: string | null;
  vectorExtensionInstalled: boolean;
  pendingMigrations: number | null;
  errorCategory: string | null;
}

export interface OllamaHealth {
  reachable: boolean;
  model: string;
  modelInstalled: boolean;
  expectedDigest: string;
  actualDigest: string | null;
  digestMatches: boolean;
  errorCategory: string | null;
}

export interface EmbeddingVerification {
  status: 'pending' | 'ok' | 'failed';
  model: string;
  expectedDimensions: number;
  dimensions: number | null;
  verifiedAt: string | null;
  errorCategory: string | null;
}

export interface ClaudeHealth {
  configured: boolean;
  model: string | null;
}

export interface HealthReport {
  status: HealthStatus;
  checkedAt: string;
  database: DatabaseHealth;
  ollama: OllamaHealth;
  embeddingVerification: EmbeddingVerification;
  claude: ClaudeHealth;
}

export class ApiError extends Error {
  readonly status: number;

  constructor(status: number, message: string) {
    super(message);
    this.name = 'ApiError';
    this.status = status;
  }
}

/** Fetches backend health. A 503 still carries a report body (database unreachable). */
export async function fetchHealth(signal?: AbortSignal): Promise<HealthReport> {
  const response = await fetch('/api/health', { signal, headers: { Accept: 'application/json' } });
  if (response.ok || response.status === 503) {
    const contentType = response.headers.get('content-type') ?? '';
    if (contentType.includes('application/json')) {
      return (await response.json()) as HealthReport;
    }
  }
  throw new ApiError(response.status, `Backend health request failed (HTTP ${response.status}).`);
}
