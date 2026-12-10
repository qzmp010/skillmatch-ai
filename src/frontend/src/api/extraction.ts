import { useQuery } from '@tanstack/react-query';
import { apiFetch } from './client';
import type { Skill } from './skills';

// Hand-written types for POST /api/ai/extract-skills and GET /api/ai/status (API_SPEC, SM-05).

export type ExtractionType = 'employee' | 'project';
export type SuggestionMatch = 'exact' | 'alias' | 'unknown';
export type SuggestedKind = 'required' | 'preferred' | 'unspecified';

export interface ExtractionRequest {
  type: ExtractionType;
  text: string;
  /** Existing project ID (project extraction only) so the server can refuse held-out projects. */
  projectId?: string;
}

export interface Suggestion {
  id: string;
  /** The skill as named in the text (model output, validated; render as plain text only). */
  name: string;
  /** Verified, whitespace-normalized excerpt of the submitted text. */
  evidence: string;
  match: SuggestionMatch;
  canonicalSkillId: string | null;
  canonicalName: string | null;
  canonicalAliases: string[];
  /** Possible catalog matches for unknown names. Not equivalent; never selected automatically. */
  possibleMatches: Skill[];
  /** Project hint only; a person must choose Required or Preferred. Null for employees. */
  kind: SuggestedKind | null;
}

export interface SuggestionWarning {
  code: string;
  name: string;
  message: string;
}

export interface ExtractionUsage {
  inputTokens: number;
  outputTokens: number;
  cacheReadInputTokens: number | null;
  cacheCreationInputTokens: number | null;
}

export interface ExtractionCost {
  status: 'estimated' | 'unavailable' | 'unknown';
  estimatedUsd: number | null;
  pricingModel: string | null;
  pricingSource: string | null;
  pricingAsOf: string | null;
  note: string;
}

export interface ExtractionResponse {
  type: ExtractionType;
  suggestions: Suggestion[];
  warnings: SuggestionWarning[];
  provider: string;
  model: string;
  promptVersion: string;
  sourceHash: string;
  usage: ExtractionUsage | null;
  cost: ExtractionCost;
  timing: { totalMs: number; providerMs: number | null };
  providerRequestId: string | null;
}

export interface ExtractionStatus {
  configured: boolean;
  provider: string;
  model: string | null;
  promptVersion: string;
  maxSourceLength: number;
  maxSuggestions: number;
  maxAttemptsPerHour: number;
  attemptsInLastHour: number;
  notice: string;
}

/** One explicit extraction request. Never called automatically (only from the Extract button). */
export function extractSkills(request: ExtractionRequest, signal?: AbortSignal): Promise<ExtractionResponse> {
  return apiFetch<ExtractionResponse>('/api/ai/extract-skills', { method: 'POST', body: JSON.stringify(request), signal });
}

/** Configuration and limits only; the server makes no provider call for this. */
export function useExtractionStatus() {
  return useQuery({
    queryKey: ['ai', 'status'],
    queryFn: ({ signal }) => apiFetch<ExtractionStatus>('/api/ai/status', { signal }),
    staleTime: 30_000,
    retry: false,
  });
}
