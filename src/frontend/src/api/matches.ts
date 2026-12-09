import { useQuery } from '@tanstack/react-query';
import { useCallback, useEffect, useRef, useState } from 'react';
import { apiFetch } from './client';

// Hand-written types mirroring POST /api/matches and GET /api/matches/options (API_SPEC, SM-03).

export type MatchStrategy = 'baseline' | 'semantic' | 'hybrid' | 'compare';

export interface SkillRef {
  skillId: string;
  name: string;
}

export interface MatchEvidence {
  skillId: string;
  name: string;
  kind: 'Required' | 'Preferred';
  source: string;
  excerpt: string | null;
}

export interface ScoreComponents {
  required: number;
  preferred: number;
  experience: number;
  targetYears: number;
  totalYears: number | null;
  contributions: { required: number; preferred: number; experience: number };
}

export interface SemanticDetail {
  cosineDistance: number;
  cosineSimilarity: number;
  score: number;
  points: number;
}

/** Hybrid contributions on the 0–100 scale (distinct from the baseline `components.contributions`). */
export interface HybridDetail {
  structuredWeight: number;
  semanticWeight: number;
  structuredPoints: number;
  semanticPoints: number;
  score: number;
}

/** Actual full-pool ranks (not only the returned top K). */
export interface FullPoolRanks {
  baseline: number;
  semantic: number | null;
  hybrid: number | null;
  poolSize: number;
}

export interface MatchResult {
  employeeId: string;
  displayName: string;
  rank: number;
  /** Score of the list's strategy: 100·B (baseline), 100·S (semantic) or 100·H (hybrid). */
  score: number;
  structuredScore: number;
  semanticScore: number | null;
  matchedRequired: SkillRef[];
  matchedPreferred: SkillRef[];
  missingPreferred: SkillRef[];
  experienceFactor: number;
  components: ScoreComponents;
  tieSize: number;
  availability: string;
  explanation: string;
  limitations: string[];
  evidence: MatchEvidence[];
  semantic: SemanticDetail | null;
  hybrid: HybridDetail | null;
  ranks: FullPoolRanks;
}

export interface GateCounts {
  missingRequiredSkill: number;
  experienceUnknown: number;
  experienceBelowMinimum: number;
  availabilityNotAvailable: number;
}

export interface EmbeddingFailure {
  entityType: 'employee' | 'project';
  entityId: string;
  category: string;
}

export interface EmbeddingRun {
  model: string;
  modelDigest: string;
  templateVersion: string;
  dimensions: number;
  generated: number;
  reused: number;
  failed: number;
  generationRequests: number;
  identityRequests: number;
  promptEvalCountTotal: number | null;
  snapshotRetried: boolean;
  failures: EmbeddingFailure[];
  note: string | null;
}

export type ColumnStatus = 'ok' | 'noEligibleCandidates' | 'unavailable';

export interface StrategyColumn {
  strategy: MatchStrategy;
  status: ColumnStatus;
  warnings: string[];
  results: MatchResult[];
}

export interface MatchResponse {
  requestedStrategy: MatchStrategy;
  effectiveStrategy: MatchStrategy;
  status: 'ok' | 'noEligibleCandidates' | 'fallback' | 'semanticUnavailable';
  warnings: string[];
  projectId: string;
  projectName: string;
  candidateCount: number;
  eligibleCount: number;
  excludedCount: number;
  excludedByGate: GateCounts;
  config: {
    scoringVersion: string;
    eligibilityVersion: string;
    weights: { required: number; preferred: number; experience: number };
    targetYears: number;
    structuredWeight: number | null;
    k: number;
    model: string | null;
    modelDigest: string | null;
    templateVersion: string | null;
  };
  timing: { totalMs: number; scoringMs: number; embeddingMs: number | null; retrievalMs: number | null };
  results: MatchResult[];
  embedding: EmbeddingRun | null;
  columns: { baseline: StrategyColumn; hybrid: StrategyColumn; semantic: StrategyColumn } | null;
}

export interface MatchOptions {
  scoringVersion: string;
  eligibilityVersion: string;
  defaultTopK: number;
  maxTopK: number;
  strategies: { name: MatchStrategy; available: boolean; note: string | null }[];
  heldOutGuard: { enabled: boolean; status: 'valid' | 'invalid'; error: string | null; lockedProjectIds: string[] };
  embedding: {
    model: string;
    modelDigest: string;
    templateVersion: string;
    dimensions: number;
    structuredWeight: number;
    verificationStatus: string;
    verifiedAt: string | null;
  } | null;
}

export interface MatchRequest {
  projectId: string;
  strategy: MatchStrategy;
  topK: number;
}

export function useMatchOptions() {
  return useQuery({
    queryKey: ['matches', 'options'],
    queryFn: ({ signal }) => apiFetch<MatchOptions>('/api/matches/options', { signal }),
  });
}

export type MatchRunState =
  | { status: 'idle' }
  | { status: 'pending'; request: MatchRequest }
  | { status: 'success'; request: MatchRequest; data: MatchResponse }
  | { status: 'error'; request: MatchRequest; error: unknown };

/**
 * Explicit, user-triggered matching. Each run gets a sequence number; `clear()` (called when the project or topK
 * changes) and every new run invalidate earlier sequence numbers and abort the earlier request, so a late
 * response can never be shown under a different selection.
 */
export function useMatchRun() {
  const [state, setState] = useState<MatchRunState>({ status: 'idle' });
  const sequence = useRef(0);
  const controller = useRef<AbortController | null>(null);

  const clear = useCallback(() => {
    sequence.current += 1;
    controller.current?.abort();
    controller.current = null;
    setState({ status: 'idle' });
  }, []);

  const run = useCallback((request: MatchRequest) => {
    sequence.current += 1;
    const mine = sequence.current;
    controller.current?.abort();
    const abort = new AbortController();
    controller.current = abort;
    setState({ status: 'pending', request });
    apiFetch<MatchResponse>('/api/matches', { method: 'POST', body: JSON.stringify(request), signal: abort.signal }).then(
      (data) => {
        if (sequence.current === mine && data.projectId === request.projectId) {
          setState({ status: 'success', request, data });
        }
      },
      (error: unknown) => {
        if (sequence.current === mine) {
          setState({ status: 'error', request, error });
        }
      },
    );
  }, []);

  useEffect(() => () => controller.current?.abort(), []);

  return { state, run, clear };
}
