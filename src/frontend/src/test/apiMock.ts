import { vi } from 'vitest';
import { jsonResponse } from './healthFixtures';

export type Handler = (url: URL, init: RequestInit | undefined) => Response | Promise<Response>;

/**
 * TEST-ONLY fetch mock. `routes` maps "METHOD /path" (path without query) to a handler. Unmatched requests
 * return 404 so tests fail loudly. Returns the vi.fn for call assertions.
 */
export function mockApi(routes: Record<string, Handler>) {
  const fn = vi.fn(async (input: RequestInfo | URL, init?: RequestInit) => {
    const url = new URL(typeof input === 'string' ? input : input instanceof URL ? input.href : input.url, 'http://localhost');
    const method = (init?.method ?? 'GET').toUpperCase();
    const handler = routes[`${method} ${url.pathname}`];
    return handler ? handler(url, init) : jsonResponse({ title: `No mock for ${method} ${url.pathname}` }, 404);
  });
  vi.stubGlobal('fetch', fn);
  return fn;
}

export function problem(status: number, title: string, errors?: Record<string, string[]>, extra: Record<string, unknown> = {}): Response {
  return new Response(JSON.stringify({ status, title, errors, ...extra }), {
    status,
    headers: { 'Content-Type': 'application/problem+json' },
  });
}

export function page<T>(items: T[], total = items.length) {
  return { items, total, page: 1, pageSize: 25 };
}

export const sampleEmployee = {
  id: '11111111-1111-4111-8111-111111111111',
  displayName: 'Rowan Ashgrove',
  title: 'Senior Backend Engineer',
  department: 'Payments Engineering',
  summary: 'Backend engineer.',
  experienceText: 'Built ledgers.',
  totalYears: 9,
  availability: 'Available',
  skills: [{ skillId: 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa', skillName: 'Java', proficiency: 4, years: 9, evidence: null, source: 'manual' }],
  certifications: [{ name: 'Synthetic Cert', issuer: 'Issuer', year: 2021 }],
  archivedAt: null,
  createdAt: '2026-12-08T00:00:00Z',
  updatedAt: '2026-12-08T00:00:00Z',
};

export const javaSkill = { id: 'aaaaaaaa-aaaa-4aaa-8aaa-aaaaaaaaaaaa', canonicalName: 'Java', category: 'Language', aliases: ['Java SE'] };
export const jsSkill = { id: 'bbbbbbbb-bbbb-4bbb-8bbb-bbbbbbbbbbbb', canonicalName: 'JavaScript', category: 'Language', aliases: ['JS'] };
