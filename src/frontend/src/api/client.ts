// Small fetch wrapper for the SkillMatch API (ARCHITECTURE: hand-written TS types + fetch + TanStack Query).
// Errors carry ProblemDetails fields so forms can show server validation next to the right input.

export class ApiError extends Error {
  readonly status: number;
  readonly fieldErrors: Record<string, string[]>;
  readonly existingSkillId?: string;
  /** Machine-readable ProblemDetails `code` extension, when the server sends one. */
  readonly code?: string;
  /** The full ProblemDetails body (for extensions such as `retryAfterSeconds`, `usage`, `cost`). */
  readonly problem: ProblemDetails;

  constructor(status: number, message: string, fieldErrors: Record<string, string[]> = {}, existingSkillId?: string, problem: ProblemDetails = {}) {
    super(message);
    this.name = 'ApiError';
    this.status = status;
    this.fieldErrors = fieldErrors;
    this.existingSkillId = existingSkillId;
    this.code = typeof problem.code === 'string' ? problem.code : undefined;
    this.problem = problem;
  }
}

export interface ProblemDetails {
  title?: string;
  detail?: string;
  errors?: Record<string, string[]>;
  existingSkillId?: string;
  code?: string;
  [extension: string]: unknown;
}

/** True when the request was aborted by the caller (AbortController); such errors must not update UI state. */
export function isAbortError(error: unknown): boolean {
  return error instanceof DOMException ? error.name === 'AbortError' : error instanceof Error && error.name === 'AbortError';
}

export async function apiFetch<T>(path: string, init: RequestInit = {}): Promise<T> {
  const headers = new Headers(init.headers);
  headers.set('Accept', 'application/json');
  if (init.body !== undefined) {
    headers.set('Content-Type', 'application/json');
  }

  let response: Response;
  try {
    response = await fetch(path, { ...init, headers });
  } catch (error) {
    if (isAbortError(error) || init.signal?.aborted) {
      throw error;
    }
    throw new ApiError(0, 'The API could not be reached. Is the backend running?');
  }

  if (response.ok) {
    if (response.status === 204) {
      return undefined as T;
    }
    return (await response.json()) as T;
  }

  let problem: ProblemDetails = {};
  const contentType = response.headers.get('content-type') ?? '';
  if (contentType.includes('json')) {
    try {
      problem = (await response.json()) as ProblemDetails;
    } catch {
      problem = {};
    }
  }

  const message = problem.title ?? `Request failed (HTTP ${response.status}).`;
  throw new ApiError(response.status, message, problem.errors ?? {}, problem.existingSkillId, problem);
}

export function errorMessage(error: unknown): string {
  return error instanceof Error ? error.message : 'Unexpected error.';
}

export function toQuery(params: Record<string, string | number | boolean | undefined | null>): string {
  const search = new URLSearchParams();
  for (const [key, value] of Object.entries(params)) {
    if (value !== undefined && value !== null && value !== '') {
      search.set(key, String(value));
    }
  }
  const text = search.toString();
  return text ? `?${text}` : '';
}

export interface PagedResult<T> {
  items: T[];
  total: number;
  page: number;
  pageSize: number;
}
