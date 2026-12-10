import { describe, expect, it } from 'vitest';
import type { EvaluationSummary } from '../../api/evaluations';
import { deriveDashboard, formatPercent, formatScore } from './evaluationView';
import raw from '../../../../../artifacts/evaluation/20261210T072239Z-test-formal-b9dc24b59e98/summary.json?raw';

// Acceptance check against the committed, immutable formal run (read-only). The page derives these values; nothing is hardcoded in it.

describe('display values for the accepted formal run', () => {
  it('match the accepted SM-06 results', () => {
    const d = deriveDashboard(JSON.parse(raw) as EvaluationSummary)!;
    expect([d.averages.suitable.baseline, d.averages.suitable.semantic, d.averages.suitable.hybrid].map(formatPercent)).toEqual(['90%', '92%', '94%']);
    expect([d.averages.found.baseline, d.averages.found.semantic, d.averages.found.hybrid].map(formatPercent)).toEqual(['59.3%', '61.5%', '62.4%']);
    expect([d.averages.ranking.baseline, d.averages.ranking.semantic, d.averages.ranking.hybrid].map(formatScore)).toEqual(['88.5/100', '92.1/100', '94.3/100']);
    expect(formatScore(d.tieAwareBaselineRanking)).toBe('90.1/100');
    expect(d.suitable).toEqual({ slots: 50, counts: { baseline: 45, semantic: 46, hybrid: 47 } });
    expect(d.rankingVsTraditional).toEqual({ better: 7, equal: 3, worse: 0, projects: 10 });
    expect(d.violations).toEqual({ count: 0, recommendations: 150 });
    expect(d.hybridMaxFound).toEqual({ achieved: 7, projects: 10 }); // the redesign brief expected 8; the verified data gives 7
    expect([d.employees, d.projectCount, d.reviewedCombinations]).toEqual([80, 10, 148]);
    expect(d.weights).toEqual({ structured: 0.6, semantic: 0.4 });
  });
});
