import Alert from '@mui/material/Alert';
import Box from '@mui/material/Box';
import Chip from '@mui/material/Chip';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import type { GateCounts, MatchResponse, MatchResult } from '../../api/matches';
import { MatchResultRow, type RowStrategy } from './MatchResultRow';

const strategyLabels: Record<RowStrategy, string> = {
  baseline: 'Baseline (structured)',
  hybrid: 'Hybrid (0.60 structured + 0.40 semantic)',
  semantic: 'Semantic only (diagnostic)',
};

function GateSummary({ gates }: { gates: GateCounts }) {
  const items = [
    { label: 'Missing a required skill', value: gates.missingRequiredSkill },
    { label: 'Total years unknown (minimum set)', value: gates.experienceUnknown },
    { label: 'Below minimum years', value: gates.experienceBelowMinimum },
    { label: 'Not Available (availability required)', value: gates.availabilityNotAvailable },
  ].filter((i) => i.value > 0);
  if (items.length === 0) {
    return null;
  }
  return (
    <Box sx={{ display: 'flex', gap: 1, flexWrap: 'wrap' }} aria-label="Exclusions by eligibility gate">
      {items.map((i) => (
        <Chip key={i.label} size="small" variant="outlined" label={`${i.label}: ${i.value}`} />
      ))}
    </Box>
  );
}

/** Pool counts, versions, timing and embedding work for the whole response (shared by every column). */
export function MatchSummary({ response }: { response: MatchResponse }) {
  const { config, embedding, timing } = response;
  return (
    <Stack spacing={1} component="section" aria-label="Matching summary">
      <Typography>
        <strong>{response.eligibleCount}</strong> eligible of {response.candidateCount} active employees ·{' '}
        <strong>{response.excludedCount}</strong> excluded by hard gates
      </Typography>
      {response.excludedCount > 0 && (
        <>
          <GateSummary gates={response.excludedByGate} />
          <Typography variant="caption" color="text.secondary">
            One employee can fail several gates, so the gate counts can add up to more than the excluded total. Archived employees are not part of
            the pool. Every strategy ranks this same eligible pool.
          </Typography>
        </>
      )}
      <Typography variant="body2" color="text.secondary">
        {config.scoringVersion} · {config.eligibilityVersion} · weights {config.weights.required} / {config.weights.preferred} /{' '}
        {config.weights.experience} · experience target {config.targetYears} years
        {config.structuredWeight !== null && ` · hybrid structured weight ${config.structuredWeight} (fixed)`} · top {config.k}
      </Typography>
      {embedding && (
        <Typography variant="body2" color="text.secondary">
          Embeddings: {embedding.model} ({embedding.modelDigest.slice(0, 19)}…, {embedding.templateVersion}, {embedding.dimensions} dims) · generated{' '}
          {embedding.generated} · reused {embedding.reused} · failed {embedding.failed} · embed requests {embedding.generationRequests} · identity
          checks {embedding.identityRequests}
          {embedding.note ? ` · ${embedding.note}` : ''}
        </Typography>
      )}
      <Typography variant="body2" color="text.secondary">
        Time: total {timing.totalMs} ms
        {timing.embeddingMs !== null && ` · embedding checks/generation ${timing.embeddingMs} ms`}
        {timing.retrievalMs !== null && ` · vector retrieval ${timing.retrievalMs} ms`} · scoring {timing.scoringMs} ms
      </Typography>
      {response.warnings.map((w) => (
        <Alert key={w} severity="warning">
          {w}
        </Alert>
      ))}
    </Stack>
  );
}

interface StrategyResultsColumnProps {
  strategy: RowStrategy;
  status: 'ok' | 'noEligibleCandidates' | 'unavailable';
  warnings: string[];
  results: MatchResult[];
  config: MatchResponse['config'];
  excludedCount: number;
  /** Displayed baseline ranks for rank-change chips in hybrid/semantic columns. */
  baselineDisplayed?: Map<string, number>;
}

/** One strategy's ranked results; shows only what the API returned (never a substitute ranking). */
export function StrategyResultsColumn({ strategy, status, warnings, results, config, excludedCount, baselineDisplayed }: StrategyResultsColumnProps) {
  const label = strategyLabels[strategy];
  return (
    <Stack spacing={2} component="section" aria-label={`${label} results`} sx={{ minWidth: 0 }}>
      <Typography variant="h6" component="h2">
        {label}
      </Typography>
      {status === 'unavailable' ? (
        <Alert severity="error">
          <strong>Unavailable.</strong> {warnings.join(' ')} No {strategy} ranking is shown, and baseline results are not substituted.
        </Alert>
      ) : status === 'noEligibleCandidates' ? (
        <Alert severity="info">
          No eligible candidates. {excludedCount} active employee(s) were excluded by the hard gates. Near matches are not shown as qualified.
        </Alert>
      ) : (
        <>
          {results.some((r) => r.tieSize > 1) && (
            <Typography variant="body2" color="text.secondary">
              “Tied (n)” means n eligible candidates have exactly the same score; their order is by employee ID only and carries no meaning.
            </Typography>
          )}
          <Stack component="ol" spacing={1.5} sx={{ p: 0, m: 0 }} aria-label={`Ranked candidates — ${label}`}>
            {results.map((r) => (
              <MatchResultRow key={r.employeeId} result={r} config={config} strategy={strategy} baselineDisplayed={baselineDisplayed} topK={config.k} />
            ))}
          </Stack>
        </>
      )}
    </Stack>
  );
}
