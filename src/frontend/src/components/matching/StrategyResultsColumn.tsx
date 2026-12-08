import Alert from '@mui/material/Alert';
import Box from '@mui/material/Box';
import Chip from '@mui/material/Chip';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import type { GateCounts, MatchResponse } from '../../api/matches';
import { MatchResultRow } from './MatchResultRow';

const strategyLabels: Record<string, string> = {
  baseline: 'Baseline (structured)',
  semantic: 'Semantic (diagnostic)',
  hybrid: 'Hybrid',
  compare: 'Compare',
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

/**
 * One strategy's ranked results. SM-04 renders one column per strategy side by side; this component only
 * shows what the API returned (no fabricated or placeholder results).
 */
export function StrategyResultsColumn({ response }: { response: MatchResponse }) {
  const { config } = response;
  return (
    <Stack spacing={2} component="section" aria-label={`${strategyLabels[response.effectiveStrategy] ?? response.effectiveStrategy} results`}>
      <div>
        <Typography variant="h6" component="h2">
          {strategyLabels[response.effectiveStrategy] ?? response.effectiveStrategy}
        </Typography>
        <Typography variant="body2" color="text.secondary">
          {config.scoringVersion} · {config.eligibilityVersion} · weights {config.weights.required} / {config.weights.preferred} /{' '}
          {config.weights.experience} · experience target {config.targetYears} years · top {config.k} · computed in {response.timing.totalMs} ms
        </Typography>
      </div>

      <div>
        <Typography>
          <strong>{response.eligibleCount}</strong> eligible of {response.candidateCount} active employees ·{' '}
          <strong>{response.excludedCount}</strong> excluded by hard gates
        </Typography>
        {response.excludedCount > 0 && (
          <>
            <GateSummary gates={response.excludedByGate} />
            <Typography variant="caption" color="text.secondary">
              One employee can fail several gates, so the gate counts can add up to more than the excluded total. Archived employees are not part of
              the pool.
            </Typography>
          </>
        )}
      </div>

      {response.warnings.map((w) => (
        <Alert key={w} severity="warning">
          {w}
        </Alert>
      ))}

      {response.status === 'noEligibleCandidates' ? (
        <Alert severity="info">
          No eligible candidates. {response.excludedCount} active employee(s) were excluded by the hard gates above. Near matches are not shown as
          qualified.
        </Alert>
      ) : (
        <>
          {response.results.some((r) => r.tieSize > 1) && (
            <Typography variant="body2" color="text.secondary">
              “Tied (n)” means n eligible candidates have exactly the same score; their order is by employee ID only and carries no meaning.
            </Typography>
          )}
          <Stack component="ol" spacing={1.5} sx={{ p: 0, m: 0 }} aria-label="Ranked candidates">
            {response.results.map((r) => (
              <MatchResultRow key={r.employeeId} result={r} config={config} />
            ))}
          </Stack>
        </>
      )}
    </Stack>
  );
}
