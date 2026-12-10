import Alert from '@mui/material/Alert';
import Chip from '@mui/material/Chip';
import CircularProgress from '@mui/material/CircularProgress';
import Paper from '@mui/material/Paper';
import Stack from '@mui/material/Stack';
import Table from '@mui/material/Table';
import TableBody from '@mui/material/TableBody';
import TableCell from '@mui/material/TableCell';
import TableHead from '@mui/material/TableHead';
import TableRow from '@mui/material/TableRow';
import Typography from '@mui/material/Typography';
import type { ReactNode } from 'react';
import { errorMessage } from '../../api/client';
import {
  useEvaluation,
  useEvaluationRuns,
  useExtractionSmoke,
  type DifferenceSummary,
  type EvaluationRunListItem,
  type EvaluationSummary,
  type LatencyStat,
  type MacroValue,
  type StrategyEvaluation,
} from '../../api/evaluations';

const strategyLabel: Record<string, string> = { baseline: 'Baseline (structured)', semantic: 'Semantic only (diagnostic)', hybrid: 'Hybrid (w = 0.60)' };
const metricLabel: Record<string, string> = { precisionAt5: 'P@5', recallAt5: 'R@5', ndcgAt5: 'NDCG@5' };

const fmt = (v: number | null | undefined, digits = 3) => (v === null || v === undefined ? 'undefined' : v.toFixed(digits));
const signed = (v: number | null) => (v === null ? 'undefined' : `${v >= 0 ? '+' : ''}${v.toFixed(3)}`);
const macro = (m: MacroValue) => `${fmt(m.mean)} (n = ${m.defined}${m.undefined > 0 ? `, ${m.undefined} undefined` : ''})`;
const short = (sha: string | null | undefined) => (sha ? sha.slice(0, 12) : '—');
const ms = (s: LatencyStat | null) =>
  s ? `median ${s.medianMs.toFixed(1)} ms · P95 ${s.p95Ms.toFixed(1)} ms (n = ${s.samples} from ${s.projects} project${s.projects === 1 ? '' : 's'})` : 'not measured';

function Section({ title, children }: { title: string; children: ReactNode }) {
  return (
    <Paper variant="outlined" sx={{ p: 3 }} component="section" aria-label={title}>
      <Typography variant="h6" component="h2" gutterBottom>
        {title}
      </Typography>
      {children}
    </Paper>
  );
}

function KindChip({ run }: { run: Pick<EvaluationRunListItem, 'kind' | 'status'> }) {
  if (run.status === 'failed') return <Chip size="small" color="error" label={`${run.kind} · failed`} />;
  if (run.kind === 'development') return <Chip size="small" label="development smoke run — not a result" />;
  if (run.kind === 'reproduction') return <Chip size="small" color="info" label="reproduction (reused frozen vectors)" />;
  return <Chip size="small" color="success" label="formal held-out run" />;
}

/**
 * Read-only Evaluation page (UI_SPEC; SM-06, D89). Shows only validated, persisted run artifacts. Before a completed formal
 * run exists it shows a labeled pending state with the CLI procedure; it never runs an evaluation and never shows sample numbers.
 */
export function EvaluationPage() {
  const runs = useEvaluationRuns();
  const list = runs.data ?? [];
  const formal = list.filter((r) => r.kind === 'formal');
  const displayed = formal.find((r) => r.status === 'completed');
  const detail = useEvaluation(displayed?.runId);
  const failedFormal = formal.filter((r) => r.status === 'failed');

  return (
    <Stack spacing={3}>
      <Typography variant="h4" component="h1">
        Evaluation
      </Typography>
      <Typography color="text.secondary">
        Read-only results of the held-out ranking experiment (baseline vs hybrid), loaded from persisted run artifacts. Nothing on this page runs or
        changes the experiment.
      </Typography>

      {runs.isLoading && <CircularProgress aria-label="Loading evaluation runs" />}
      {runs.isError && <Alert severity="error">Evaluation runs could not be loaded: {errorMessage(runs.error)}</Alert>}

      {runs.isSuccess && !displayed && (
        <Alert severity="info" variant="outlined">
          <Typography sx={{ fontWeight: 600 }}>Pending — no completed formal evaluation run exists yet.</Typography>
          <Typography variant="body2">
            No metrics are shown until the freeze-gated runner has completed a formal held-out run. The run is executed only from the command line after
            separate owner approval: commit the implementation, run <code>skillmatch evaluate freeze --commit &lt;sha&gt;</code>, commit the manifest alone,
            then run <code>skillmatch evaluate run --split test --confirm-held-out-evaluation</code> (see README).
          </Typography>
        </Alert>
      )}

      {failedFormal.length > 0 && (
        <Alert severity="error">
          {failedFormal.length} formal run{failedFormal.length === 1 ? '' : 's'} failed and produced no results ({failedFormal.map((r) => r.runId).join(', ')}). Failed runs are
          kept for disclosure.
        </Alert>
      )}

      {list.length > 0 && (
        <Section title="Runs found">
          <Stack component="ul" spacing={1} sx={{ listStyle: 'none', p: 0, m: 0 }}>
            {list.map((r) => (
              <Stack component="li" key={r.runId} direction="row" spacing={1} sx={{ alignItems: 'center', flexWrap: 'wrap', rowGap: 1 }}>
                <Typography variant="body2" sx={{ fontFamily: 'monospace' }}>
                  {r.runId}
                </Typography>
                <KindChip run={r} />
                {r.runId === displayed?.runId && <Chip size="small" variant="outlined" label="displayed below" />}
              </Stack>
            ))}
          </Stack>
        </Section>
      )}

      {detail.isLoading && displayed && <CircularProgress aria-label="Loading evaluation run" />}
      {detail.isError && <Alert severity="error">The run could not be loaded: {errorMessage(detail.error)}</Alert>}
      {detail.data && <RunDetail s={detail.data} />}

      <CostSection />
      <MethodologySection />
    </Stack>
  );
}

function RunDetail({ s }: { s: EvaluationSummary }) {
  const a = s.aggregate;
  const strategy = (p: EvaluationSummary['projects'][number], name: string) => p.strategies.find((x) => x.strategy === name) as StrategyEvaluation;
  return (
    <>
      <Section title="Run and freeze">
        <Stack spacing={0.5}>
          <Typography variant="body2">
            Run <code>{s.runId}</code> <KindChip run={s} /> · finished {new Date(s.finishedAt).toLocaleString()}
          </Typography>
          <Typography variant="body2">
            Implementation commit (C) <code>{short(s.identity.implementationCommit)}</code> · freeze commit (F) <code>{short(s.identity.freezeCommit)}</code> ·
            manifest SHA-256 <code>{short(s.identity.manifestSha256)}</code> · rankings SHA-256 <code>{short(s.rankingsSha256)}</code>
          </Typography>
          <Typography variant="body2">
            {s.configuration.eligibilityVersion} · {s.configuration.scoringVersion} · {s.configuration.metricsVersion} · K = {s.configuration.k} · relevant = grade ≥{' '}
            {s.configuration.relevantGrade} · hybrid w = {s.configuration.structuredWeight.toFixed(2)} · {s.configuration.modelId} (
            <code>{short(s.configuration.modelDigest.replace('sha256:', ''))}</code>), {s.configuration.templateVersion}, {s.configuration.dimensions} dimensions
          </Typography>
          <Typography variant="body2">
            Dataset {s.dataset.version} ({s.dataset.employees} employees, {s.dataset.projects} projects) · labels SHA-256 <code>{short(s.dataset.labelsSha256)}</code>
          </Typography>
        </Stack>
      </Section>

      {s.status === 'failed' && (
        <Alert severity="error">
          This run failed; it has no results. {s.failures.join(' ')}
        </Alert>
      )}

      {a && (
        <Section title="Aggregate metrics (macro averages over primary-metric projects)">
          <Typography variant="body2" color="text.secondary" gutterBottom>
            {a.primaryProjects} held-out projects are in the primary metrics. Undefined values (no relevant candidate for R@5, ideal DCG of zero for NDCG@5) are
            excluded from averages and shown as “undefined”, never as zero.
          </Typography>
          <Table size="small" aria-label="Aggregate metrics">
            <TableHead>
              <TableRow>
                <TableCell>Strategy</TableCell>
                <TableCell>P@5</TableCell>
                <TableCell>R@5</TableCell>
                <TableCell>NDCG@5</TableCell>
                <TableCell>Tie-aware P@5</TableCell>
                <TableCell>Tie-aware R@5</TableCell>
                <TableCell>Tie-aware NDCG@5</TableCell>
              </TableRow>
            </TableHead>
            <TableBody>
              {a.strategies.map((x) => (
                <TableRow key={x.strategy}>
                  <TableCell>{strategyLabel[x.strategy] ?? x.strategy}</TableCell>
                  <TableCell>{macro(x.precisionAtK)}</TableCell>
                  <TableCell>{macro(x.recallAtK)}</TableCell>
                  <TableCell>{macro(x.ndcgAtK)}</TableCell>
                  <TableCell>{macro(x.expectedPrecisionAtK)}</TableCell>
                  <TableCell>{macro(x.expectedRecallAtK)}</TableCell>
                  <TableCell>{macro(x.expectedNdcgAtK)}</TableCell>
                </TableRow>
              ))}
            </TableBody>
          </Table>
          <DifferenceTable title="Hybrid − baseline (deterministic UUID-ordered baseline)" rows={a.hybridMinusBaseline} />
          <DifferenceTable title="Hybrid − tie-aware expected baseline" rows={a.hybridMinusExpectedBaseline} />
          <Typography variant="body2" sx={{ mt: 2 }}>
            Required-skill violations: {a.requiredSkillViolations} of {a.resultsReturned} returned results. Baseline ties: {a.baselineTies.projectsWithTies} of{' '}
            {a.primaryProjects} projects have tied baseline scores ({a.baselineTies.tiedCandidates} of {a.baselineTies.eligibleCandidates} eligible candidates are in a
            tie); {a.baselineTies.projectsWithStraddlingTie} have a tie crossing rank 5.
          </Typography>
          <Typography variant="body2">
            Sampled ineligible candidates graded relevant: {a.ineligibleSampledGradedRelevant} of {a.ineligibleSampled} sampled (a sample finding, not a population
            rate; never part of the ranking metrics).
          </Typography>
        </Section>
      )}

      {a && (
        <Section title="Per-project comparison">
          <Table size="small" aria-label="Per-project comparison">
            <TableHead>
              <TableRow>
                <TableCell>Project</TableCell>
                <TableCell>Eligible (labels)</TableCell>
                <TableCell>Baseline P / R / NDCG</TableCell>
                <TableCell>Hybrid P / R / NDCG</TableCell>
                <TableCell>Semantic P / R / NDCG</TableCell>
                <TableCell>Baseline ties (crossing rank 5)</TableCell>
              </TableRow>
            </TableHead>
            <TableBody>
              {s.projects.map((p) => {
                const b = strategy(p, 'baseline');
                const h = strategy(p, 'hybrid');
                const se = strategy(p, 'semantic');
                const triple = (x: StrategyEvaluation) =>
                  x.deterministic ? `${fmt(x.deterministic.precisionAtK)} / ${fmt(x.deterministic.recallAtK)} / ${fmt(x.deterministic.ndcgAtK)}` : 'excluded';
                return (
                  <TableRow key={p.projectId}>
                    <TableCell>
                      {p.key}
                      {p.experienceSaturated ? ' (E = 1: minimum years)' : ''}
                      {!p.inPrimaryMetrics && p.exclusionReason ? ` — excluded: ${p.exclusionReason}` : ''}
                    </TableCell>
                    <TableCell>
                      {p.eligibleCount} ({p.reviewedEligibleLabels}/{p.eligibleCount} reviewed)
                    </TableCell>
                    <TableCell>{triple(b)}</TableCell>
                    <TableCell>{triple(h)}</TableCell>
                    <TableCell>{triple(se)}</TableCell>
                    <TableCell>
                      {b.tieGroupCount} ({b.straddlingGroups.length})
                    </TableCell>
                  </TableRow>
                );
              })}
            </TableBody>
          </Table>
        </Section>
      )}

      {s.timing && (
        <Section title="Latency (local hardware)">
          <Stack spacing={0.5}>
            <Typography variant="body2">Baseline computation, all projects: {ms(s.timing.baseline)}</Typography>
            <Typography variant="body2">Baseline computation, matched projects: {ms(s.timing.baselineMatched)}</Typography>
            <Typography variant="body2">Semantic + hybrid computation (zero-eligible projects excluded): {ms(s.timing.semanticHybridTotal)}</Typography>
            <Typography variant="body2">
              of which embedding-cache verification {ms(s.timing.semanticHybridEmbeddingCheck)}; retrieval {ms(s.timing.semanticHybridRetrieval)}; scoring{' '}
              {ms(s.timing.semanticHybridScoring)}
            </Typography>
            <Typography variant="body2">
              Cold held-out query generation: {s.timing.coldQueryGeneration.length} project
              {s.timing.coldQueryGeneration.length === 1 ? '' : 's'}
              {s.timing.coldQueryGeneration.length > 0
                ? ` (${Math.min(...s.timing.coldQueryGeneration.map((c) => c.totalMs)).toFixed(0)}–${Math.max(...s.timing.coldQueryGeneration.map((c) => c.totalMs)).toFixed(0)} ms each)`
                : ' (not part of this run)'}
            </Typography>
            <Typography variant="caption" color="text.secondary">
              {s.timing.method}. {s.embeddings?.policy}
            </Typography>
          </Stack>
        </Section>
      )}
    </>
  );
}

function DifferenceTable({ title, rows }: { title: string; rows: { metric: string; summary: DifferenceSummary }[] }) {
  return (
    <>
      <Typography variant="subtitle2" sx={{ mt: 2 }}>
        {title}
      </Typography>
      <Table size="small" aria-label={title}>
        <TableHead>
          <TableRow>
            <TableCell>Metric</TableCell>
            <TableCell>Mean difference</TableCell>
            <TableCell>Better / equal / worse (projects)</TableCell>
          </TableRow>
        </TableHead>
        <TableBody>
          {rows.map((r) => (
            <TableRow key={r.metric}>
              <TableCell>{metricLabel[r.metric] ?? r.metric}</TableCell>
              <TableCell>{signed(r.summary.meanDifference)}</TableCell>
              <TableCell>
                {r.summary.better} / {r.summary.equal} / {r.summary.worse} of {r.summary.projects}
              </TableCell>
            </TableRow>
          ))}
        </TableBody>
      </Table>
    </>
  );
}

function CostSection() {
  const smoke = useExtractionSmoke();
  return (
    <Section title="Cost">
      <Typography variant="body2">Ranking experiment: $0 provider fee (local Ollama and PostgreSQL; no Claude calls). This is not a total computational cost.</Typography>
      {smoke.data ? (
        <Typography variant="body2">
          Separate SM-05 extraction smoke test ({smoke.data.model}): {smoke.data.agentRequests} agent requests, {smoke.data.successfulRequests} successful; known estimated
          cost ${smoke.data.knownEstimatedUsd.toFixed(6)} (estimate from reported tokens, prices as of {smoke.data.pricingAsOf}, not billing).{' '}
          {smoke.data.unknownCostNote}
        </Typography>
      ) : (
        <Typography variant="body2">Separate extraction smoke test: no record found.</Typography>
      )}
    </Section>
  );
}

function MethodologySection() {
  return (
    <Section title="Method and limitations">
      <Stack component="ul" spacing={0.5} sx={{ m: 0, pl: 2.5 }}>
        <Typography component="li" variant="body2">
          Deterministic metrics use the actual system order (ties broken by employee UUID). Tie-aware metrics give the expected value when tied candidates are
          ordered at random; a hybrid gain over the deterministic baseline that disappears against the tie-aware baseline may only reflect S breaking arbitrary
          ties.
        </Typography>
        <Typography component="li" variant="body2">
          Effective hybrid weights: without a positive minimum-experience gate H = 0.27 + 0.24·P + 0.09·E + 0.40·S; with one (E = 1 for every eligible candidate) H =
          0.36 + 0.24·P + 0.40·S. The nominal “60/40” overstates the structured share.
        </Typography>
        <Typography component="li" variant="body2">
          Synthetic, AI-assisted (Claude Code) employee and project data and provisional labels; one human reviewer, who was partially exposed to the aggregate
          provisional grade distribution and one provisional judgment before the blind review.
        </Typography>
        <Typography component="li" variant="body2">
          Small sample (10 held-out projects): differences are reported without statistical-significance claims. Shorter synthetic texts may favor structured
          matching.
        </Typography>
        <Typography component="li" variant="body2">
          Semantic similarity uses floating-point vectors (deterministic on one machine, not guaranteed bit-identical elsewhere); S compresses the cosine range.
          Latency depends on local hardware.
        </Typography>
        <Typography component="li" variant="body2">
          Both strategies share the same hard eligibility gates; relevant people excluded by a gate are estimated only from a small sample. No claim is made about
          real-world staffing effectiveness; recommendations are advisory and fictional.
        </Typography>
      </Stack>
    </Section>
  );
}
