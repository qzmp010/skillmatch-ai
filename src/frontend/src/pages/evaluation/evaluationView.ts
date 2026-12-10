import type { EvaluationSummary, MetricValues, ProjectEvaluation, StrategyAggregate } from '../../api/evaluations';

// Frontend-only display helpers for the general-audience Evaluation page (UI_SPEC; D94). Every value is derived from the
// persisted run summary at full precision; rounding happens only in the format helpers below. Nothing is hardcoded.

export type StrategyKey = 'baseline' | 'semantic' | 'hybrid';
export type MeasureKey = 'suitable' | 'found' | 'ranking';
export type Outcome = 'improved' | 'unchanged' | 'worse';

export const STRATEGIES: readonly { key: StrategyKey; label: string; color: string }[] = [
  { key: 'baseline', label: 'Traditional', color: '#64748B' },
  { key: 'semantic', label: 'AI-powered', color: '#6366F1' },
  { key: 'hybrid', label: 'Hybrid', color: '#0D9488' },
];

export const MEASURES: readonly { key: MeasureKey; label: string }[] = [
  { key: 'suitable', label: 'Suitable recommendations' },
  { key: 'found', label: 'Suitable employees found' },
  { key: 'ranking', label: 'Ranking quality' },
];

const aggregateField = { suitable: 'precisionAtK', found: 'recallAtK', ranking: 'ndcgAtK' } as const;
const metricField = { suitable: 'precisionAtK', found: 'recallAtK', ranking: 'ndcgAtK' } as const;

/** Percentage with at most one decimal (94%, 59.3%). Ranking quality uses {@link formatScore} instead. */
export function formatPercent(v: number | null | undefined): string {
  if (v === null || v === undefined) return 'Not available';
  return `${(v * 100).toFixed(1).replace(/\.0$/, '')}%`;
}

/** Ranking-quality score on a 0–100 scale (88.5/100); deliberately not a percentage. */
export function formatScore(v: number | null | undefined): string {
  if (v === null || v === undefined) return 'Not available';
  return `${(v * 100).toFixed(1)}/100`;
}

export function formatMeasure(measure: MeasureKey, v: number | null | undefined): string {
  return measure === 'ranking' ? formatScore(v) : formatPercent(v);
}

export function compare(hybrid: number | null | undefined, baseline: number | null | undefined): Outcome | null {
  if (hybrid === null || hybrid === undefined || baseline === null || baseline === undefined) return null;
  return hybrid > baseline ? 'improved' : hybrid < baseline ? 'worse' : 'unchanged';
}

export interface ProjectRow {
  id: string;
  name: string;
  included: boolean;
  values: Record<MeasureKey, Record<StrategyKey, number | null>>;
}

export interface Dashboard {
  projectCount: number;
  employees: number;
  reviewedCombinations: number;
  k: number;
  weights: { structured: number; semantic: number };
  /** Macro averages per measure and strategy (null when unavailable). */
  averages: Record<MeasureKey, Record<StrategyKey, number | null>>;
  tieAwareBaselineRanking: number | null;
  suitable: { slots: number; counts: Record<StrategyKey, number> } | null;
  /** Projects where hybrid found as many suitable employees as a K-person shortlist allows. */
  hybridMaxFound: { achieved: number; projects: number } | null;
  rankingVsTraditional: { better: number; equal: number; worse: number; projects: number } | null;
  violations: { count: number; recommendations: number };
  projects: ProjectRow[];
}

function metric(p: ProjectEvaluation, key: StrategyKey): MetricValues | null {
  return p.strategies.find((s) => s.strategy === key)?.deterministic ?? null;
}

/** Derives everything the page shows. Returns null when the summary has no completed aggregate. */
export function deriveDashboard(s: EvaluationSummary): Dashboard | null {
  const a = s.aggregate;
  if (s.status !== 'completed' || !a) return null;

  const byStrategy = (key: StrategyKey): StrategyAggregate | undefined => a.strategies.find((x) => x.strategy === key);
  const averages = Object.fromEntries(
    (['suitable', 'found', 'ranking'] as const).map((m) => [
      m,
      Object.fromEntries(STRATEGIES.map(({ key }) => [key, byStrategy(key)?.[aggregateField[m]].mean ?? null])),
    ]),
  ) as Dashboard['averages'];

  const primary = s.projects.filter((p) => p.inPrimaryMetrics);
  const k = s.configuration.k;

  // Suitable recommendations as counts: relevant results in each top K, over K slots per primary project (P@K's fixed denominator).
  const allMeasured = primary.length > 0 && primary.every((p) => STRATEGIES.every(({ key }) => metric(p, key) !== null));
  const suitable = allMeasured
    ? {
        slots: k * primary.length,
        counts: Object.fromEntries(STRATEGIES.map(({ key }) => [key, primary.reduce((n, p) => n + metric(p, key)!.relevantInTopK, 0)])) as Record<StrategyKey, number>,
      }
    : null;

  const withRecall = primary.map((p) => metric(p, 'hybrid')).filter((m): m is MetricValues => m !== null && m.recallAtK !== null);
  const hybridMaxFound =
    withRecall.length > 0
      ? { achieved: withRecall.filter((m) => m.relevantInTopK === Math.min(k, m.relevantInPool)).length, projects: withRecall.length }
      : null;

  const ndcg = a.hybridMinusBaseline.find((d) => d.metric === 'ndcgAt5')?.summary;
  const rankingVsTraditional = ndcg && ndcg.projects > 0 ? { better: ndcg.better, equal: ndcg.equal, worse: ndcg.worse, projects: ndcg.projects } : null;

  const projects: ProjectRow[] = s.projects.map((p) => ({
    id: p.projectId,
    name: p.name,
    included: p.inPrimaryMetrics,
    values: Object.fromEntries(
      (['suitable', 'found', 'ranking'] as const).map((m) => [
        m,
        Object.fromEntries(STRATEGIES.map(({ key }) => [key, p.inPrimaryMetrics ? (metric(p, key)?.[metricField[m]] ?? null) : null])),
      ]),
    ) as ProjectRow['values'],
  }));

  return {
    projectCount: s.projects.length,
    employees: s.dataset.employees,
    reviewedCombinations: s.projects.reduce((n, p) => n + p.reviewedEligibleLabels + (p.ineligibleSample?.sampled ?? 0), 0),
    k,
    weights: { structured: s.configuration.structuredWeight, semantic: s.configuration.semanticWeight },
    averages,
    tieAwareBaselineRanking: byStrategy('baseline')?.expectedNdcgAtK.mean ?? null,
    suitable,
    hybridMaxFound,
    rankingVsTraditional,
    violations: { count: a.requiredSkillViolations, recommendations: a.resultsReturned },
    projects,
  };
}
