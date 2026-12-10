import Accordion from '@mui/material/Accordion';
import AccordionDetails from '@mui/material/AccordionDetails';
import AccordionSummary from '@mui/material/AccordionSummary';
import Alert from '@mui/material/Alert';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import Paper from '@mui/material/Paper';
import Stack from '@mui/material/Stack';
import ToggleButton from '@mui/material/ToggleButton';
import ToggleButtonGroup from '@mui/material/ToggleButtonGroup';
import Typography from '@mui/material/Typography';
import { useState, type ReactNode } from 'react';
import { useEvaluation, useEvaluationRuns } from '../../api/evaluations';
import { LoadingState } from '../../components/QueryState';
import { brand, headingFont } from '../../theme';
import {
  compare,
  deriveDashboard,
  formatMeasure,
  formatPercent,
  formatScore,
  MEASURES,
  STRATEGIES,
  type Dashboard,
  type MeasureKey,
  type Outcome,
  type StrategyKey,
} from './evaluationView';
import {
  ChecklistIcon,
  ChevronIcon,
  Columns,
  FolderIcon,
  MergeIcon,
  OutcomeBadge,
  OutcomeTile,
  PersonIcon,
  ReviewedIcon,
  Section,
  ShieldIcon,
  SparkleIcon,
  StrategyBars,
  type BarRow,
} from './EvaluationVisuals';

/**
 * Read-only Evaluation page for a general audience (UI_SPEC; D94). It shows the latest completed formal run only, derived
 * entirely from the persisted summary. Technical provenance, latency and cost stay in the repository (docs/EVALUATION_RESULTS.md
 * and artifacts/evaluation/); nothing here runs, changes or reruns an evaluation.
 */
export function EvaluationPage() {
  const runs = useEvaluationRuns();
  const displayed = runs.data?.find((r) => r.kind === 'formal' && r.status === 'completed');
  const detail = useEvaluation(displayed?.runId);
  const dashboard = detail.data ? deriveDashboard(detail.data) : null;

  let body: ReactNode;
  if (runs.isLoading || (displayed && detail.isLoading)) {
    body = <LoadingState label="Loading evaluation results…" />;
  } else if (runs.isError || detail.isError) {
    body = (
      <Alert
        severity="error"
        action={
          <Button color="inherit" size="small" onClick={() => void (runs.isError ? runs.refetch() : detail.refetch())}>
            Try again
          </Button>
        }
      >
        Evaluation results couldn’t be loaded right now. Please try again in a moment.
      </Alert>
    );
  } else if (!displayed || !dashboard) {
    body = (
      <Paper variant="outlined" sx={{ p: 4, textAlign: 'center' }}>
        <Typography variant="h6" component="p">
          Evaluation results are not available yet.
        </Typography>
        <Typography color="text.secondary">Results appear here once a final evaluation has been completed.</Typography>
      </Paper>
    );
  } else {
    body = <Results d={dashboard} />;
  }

  return (
    <Stack spacing={3}>
      <Box>
        <Typography variant="overline" component="h1" color="text.secondary" sx={{ fontSize: '0.85rem', letterSpacing: 1.2 }}>
          Evaluation Results
        </Typography>
        <Typography variant="h3" component="h2" sx={{ fontWeight: 700, fontSize: { xs: '1.9rem', md: '2.6rem' } }}>
          Does AI improve project matching?
        </Typography>
        <Typography color="text.secondary" sx={{ mt: 1, maxWidth: 720, fontSize: '1.1rem' }}>
          See how traditional matching, AI-powered matching and a combination of both performed across{' '}
          {dashboard ? `${dashboard.projectCount} test projects` : 'our test projects'}.
        </Typography>
      </Box>
      {body}
    </Stack>
  );
}

const color = (key: StrategyKey) => STRATEGIES.find((s) => s.key === key)!.color;
const rows = (values: Record<StrategyKey, number | null>, measure: MeasureKey): BarRow[] =>
  STRATEGIES.map((s) => ({ label: s.label, color: s.color, value: values[s.key], display: formatMeasure(measure, values[s.key]) }));

function Results({ d }: { d: Dashboard }) {
  return (
    <>
      <Headline d={d} />
      <HowItWorks d={d} />
      <HowWeTested d={d} />
      <BestApproach d={d} />
      <WhyHybrid d={d} />
      <ByProject d={d} />
      <Conclusion d={d} />
    </>
  );
}

function SummaryCard({ value, label, detail, tag, icon }: { value: string; label: string; detail: string; tag?: string; icon?: ReactNode }) {
  return (
    <Paper variant="outlined" sx={{ p: 3, borderTop: `4px solid ${color('hybrid')}`, display: 'flex', flexDirection: 'column', gap: 0.5 }}>
      {tag && (
        <Typography variant="caption" sx={{ color: '#115E59', fontWeight: 700, textTransform: 'uppercase', letterSpacing: 0.6 }}>
          {tag}
        </Typography>
      )}
      <Stack direction="row" spacing={1} sx={{ alignItems: 'center' }}>
        {icon}
        <Typography component="p" sx={{ fontFamily: headingFont, fontSize: { xs: '2.25rem', md: '2.6rem' }, fontWeight: 800, lineHeight: 1.1, fontVariantNumeric: 'tabular-nums' }}>
          {value}
        </Typography>
      </Stack>
      <Typography component="p" sx={{ fontWeight: 600, fontSize: '1.05rem' }}>
        {label}
      </Typography>
      <Typography variant="body2" color="text.secondary">
        {detail}
      </Typography>
    </Paper>
  );
}

function trend(hybrid: number | null, traditional: number | null, fmt: (v: number | null) => string): string {
  const o = compare(hybrid, traditional);
  if (o === 'improved') return `Up from ${fmt(traditional)} with traditional matching`;
  if (o === 'worse') return `Down from ${fmt(traditional)} with traditional matching`;
  if (o === 'unchanged') return `The same as traditional matching`;
  return 'No comparison with traditional matching available';
}

function Headline({ d }: { d: Dashboard }) {
  const r = d.rankingVsTraditional;
  return (
    <Box component="section" aria-label="Key results">
      <Columns>
        <SummaryCard
          tag="Hybrid vs. traditional"
          value={formatPercent(d.averages.suitable.hybrid)}
          label="Suitable recommendations"
          detail={trend(d.averages.suitable.hybrid, d.averages.suitable.baseline, formatPercent)}
        />
        <SummaryCard
          tag="Hybrid vs. traditional"
          value={r ? `${r.better} of ${r.projects}` : 'Not available'}
          label="Projects ranked better"
          detail={r ? `${r.equal} unchanged, ${r.worse === 0 ? 'none' : r.worse} worse` : 'No project comparison available'}
        />
        <SummaryCard
          tag="All approaches"
          icon={<ShieldIcon sx={{ color: color('hybrid'), fontSize: 36 }} />}
          value={String(d.violations.count)}
          label="Recommendations missing required skills"
          detail={`Across ${d.violations.recommendations} recommendations`}
        />
      </Columns>
    </Box>
  );
}

function ApproachCard({ strategy, icon, title, text }: { strategy: StrategyKey; icon: ReactNode; title: string; text: string }) {
  return (
    <Paper variant="outlined" sx={{ p: 2.5, borderLeft: `4px solid ${color(strategy)}` }}>
      <Stack direction="row" spacing={1.5} sx={{ alignItems: 'center', mb: 1 }}>
        <Box sx={{ color: color(strategy), display: 'flex' }}>{icon}</Box>
        <Typography component="h3" sx={{ fontFamily: headingFont, fontWeight: 700, fontSize: '1.05rem' }}>
          {title}
        </Typography>
      </Stack>
      <Typography variant="body2" color="text.secondary">
        {text}
      </Typography>
    </Paper>
  );
}

function HowItWorks({ d }: { d: Dashboard }) {
  const pct = (w: number) => `${Math.round(w * 100)}%`;
  return (
    <Section id="eval-how-it-works" title="How matching works">
      <Columns>
        <ApproachCard strategy="baseline" icon={<ChecklistIcon fontSize="large" />} title="Traditional matching" text="Matches listed skills and years of experience." />
        <ApproachCard strategy="semantic" icon={<SparkleIcon fontSize="large" />} title="AI-powered matching" text="Compares the meaning of previous work with project requirements." />
        <ApproachCard strategy="hybrid" icon={<MergeIcon fontSize="large" />} title="Hybrid matching" text="Combines traditional qualifications with AI-powered matching." />
      </Columns>
      <Box
        role="img"
        aria-label={`Hybrid matching combines ${pct(d.weights.structured)} traditional matching with ${pct(d.weights.semantic)} AI-powered matching.`}
        sx={{ mt: 3, maxWidth: 640, mx: 'auto' }}
      >
        <Box sx={{ display: 'flex', gap: 0.5 }}>
          <Box sx={{ width: `${d.weights.structured * 100}%`, height: 18, bgcolor: color('baseline'), borderRadius: '9px 0 0 9px' }} />
          <Box sx={{ width: `${d.weights.semantic * 100}%`, height: 18, bgcolor: color('semantic'), borderRadius: '0 9px 9px 0' }} />
        </Box>
        <Box sx={{ display: 'flex', gap: 0.5, mt: 0.75 }} aria-hidden>
          <Typography variant="body2" sx={{ width: `${d.weights.structured * 100}%`, fontWeight: 600 }}>
            {pct(d.weights.structured)} Traditional
          </Typography>
          <Typography variant="body2" sx={{ width: `${d.weights.semantic * 100}%`, fontWeight: 600 }}>
            + {pct(d.weights.semantic)} AI-powered
          </Typography>
        </Box>
        <Typography aria-hidden sx={{ textAlign: 'center', fontSize: '1.4rem', lineHeight: 1.2, color: 'text.secondary' }}>
          ↓
        </Typography>
        <Box sx={{ mx: 'auto', width: 'fit-content', px: 2.5, py: 0.75, borderRadius: 5, border: `2px solid ${color('hybrid')}`, color: '#115E59', fontWeight: 700 }} aria-hidden>
          Hybrid matching
        </Box>
      </Box>
      <Typography variant="body2" color="text.secondary" sx={{ mt: 2.5, textAlign: 'center' }}>
        All three approaches require employees to meet mandatory qualifications first.
      </Typography>
    </Section>
  );
}

function Stat({ icon, value, label }: { icon: ReactNode; value: number; label: string }) {
  return (
    <Stack direction="row" spacing={1.5} sx={{ alignItems: 'center' }}>
      <Box sx={{ width: 48, height: 48, borderRadius: '50%', bgcolor: '#EEF2FF', color: '#3730A3', display: 'grid', placeItems: 'center', flexShrink: 0 }}>{icon}</Box>
      <Box>
        <Typography component="p" sx={{ fontFamily: headingFont, fontSize: '1.8rem', fontWeight: 800, lineHeight: 1.1, fontVariantNumeric: 'tabular-nums' }}>
          {value}
        </Typography>
        <Typography variant="body2" color="text.secondary">
          {label}
        </Typography>
      </Box>
    </Stack>
  );
}

function Steps({ steps, label }: { steps: string[]; label: string }) {
  return (
    <Box component="ol" aria-label={label} sx={{ listStyle: 'none', p: 0, m: 0, display: 'flex', flexDirection: { xs: 'column', sm: 'row' }, alignItems: 'stretch', gap: 1 }}>
      {steps.map((s, i) => (
        <Box component="li" key={s} sx={{ display: 'flex', flexDirection: { xs: 'column', sm: 'row' }, alignItems: 'center', gap: 1, flex: 1 }}>
          <Box sx={{ flex: 1, width: '100%', p: 1.5, borderRadius: 1.5, bgcolor: 'background.default', border: 1, borderColor: 'divider', textAlign: 'center' }}>
            <Typography variant="caption" color="text.secondary" sx={{ fontWeight: 700 }}>
              Step {i + 1}
            </Typography>
            <Typography variant="body2" sx={{ fontWeight: 600 }}>
              {s}
            </Typography>
          </Box>
          {i < steps.length - 1 && (
            <Typography aria-hidden color="text.secondary" sx={{ fontSize: '1.3rem', transform: { xs: 'rotate(90deg)', sm: 'none' } }}>
              →
            </Typography>
          )}
        </Box>
      ))}
    </Box>
  );
}

function HowWeTested({ d }: { d: Dashboard }) {
  return (
    <Section id="eval-how-tested" title="How we tested it">
      <Columns>
        <Stat icon={<PersonIcon />} value={d.employees} label="fictional employees" />
        <Stat icon={<FolderIcon />} value={d.projectCount} label="final test projects" />
        <Stat icon={<ReviewedIcon />} value={d.reviewedCombinations} label="human-reviewed employee–project combinations" />
      </Columns>
      <Box sx={{ mt: 3 }}>
        <Steps
          label="How the test worked"
          steps={[`Recommend ${d.k === 5 ? 'five' : d.k} employees per project`, 'Compare with human judgments', 'Measure recommendation quality']}
        />
      </Box>
      <Typography variant="body2" sx={{ mt: 2.5 }}>
        We tested all three approaches on the same projects and compared their recommendations against human-reviewed judgments.
      </Typography>
      <Typography variant="body2" color="text.secondary" sx={{ mt: 0.5 }}>
        The matching rules were fixed before the final test.
      </Typography>
    </Section>
  );
}

function Comparison({ id, title, explanation, children, takeaway }: { id: string; title: string; explanation: string; children: ReactNode; takeaway?: string | null }) {
  return (
    <Box component="article" aria-labelledby={id} sx={{ p: { xs: 2, md: 2.5 }, borderRadius: 2, border: 1, borderColor: 'divider', bgcolor: 'background.paper' }}>
      <Typography id={id} variant="h6" component="h3" sx={{ fontWeight: 700 }}>
        {title}
      </Typography>
      <Typography variant="body2" color="text.secondary" sx={{ mb: 2 }}>
        {explanation}
      </Typography>
      {children}
      {takeaway && (
        <Typography variant="body2" sx={{ mt: 2, pl: 1.5, borderLeft: `3px solid ${color('hybrid')}`, fontWeight: 600 }}>
          {takeaway}
        </Typography>
      )}
    </Box>
  );
}

function ShortlistExample({ k }: { k: number }) {
  const suitable = k + 3;
  return (
    <Box
      role="img"
      aria-label={`Example: ${suitable} suitable employees, but a ${k}-person shortlist can include only ${k} of them; ${suitable - k} are not included.`}
      sx={{ mt: 2.5, display: 'flex', flexWrap: 'wrap', alignItems: 'center', gap: 1.5 }}
    >
      <Typography variant="caption" color="text.secondary" sx={{ fontWeight: 700, width: '100%' }}>
        Example
      </Typography>
      <Box sx={{ display: 'flex', gap: 0.25, p: 1, borderRadius: 1.5, border: `2px solid ${color('hybrid')}`, position: 'relative' }}>
        {Array.from({ length: k }, (_, i) => (
          <PersonIcon key={i} sx={{ color: color('hybrid') }} />
        ))}
        <Typography variant="caption" sx={{ position: 'absolute', top: -10, left: 8, px: 0.5, bgcolor: 'background.paper', color: '#115E59', fontWeight: 700 }}>
          Top-{k === 5 ? 'five' : k} shortlist
        </Typography>
      </Box>
      <Box sx={{ display: 'flex', gap: 0.25, alignItems: 'center' }}>
        {Array.from({ length: suitable - k }, (_, i) => (
          <PersonIcon key={i} sx={{ color: brand.mutedIcon }} />
        ))}
        <Typography variant="caption" color="text.secondary" sx={{ ml: 0.5 }}>
          Not included
        </Typography>
      </Box>
      <Typography variant="body2" color="text.secondary" sx={{ width: '100%' }}>
        When more than {k === 5 ? 'five' : k} employees are suitable, a {k === 5 ? 'five' : k}-person shortlist cannot include everyone.
      </Typography>
    </Box>
  );
}

function OrderingExample() {
  const list = (title: string, items: string[]) => (
    <Box>
      <Typography variant="caption" color="text.secondary" sx={{ fontWeight: 700 }}>
        {title}
      </Typography>
      <Box component="ol" sx={{ m: 0, pl: 2.5 }}>
        {items.map((x, i) => (
          <Typography component="li" variant="body2" key={i} sx={{ fontWeight: x.startsWith('Excellent') ? 700 : 400 }}>
            {x}
          </Typography>
        ))}
      </Box>
    </Box>
  );
  return (
    <Box sx={{ mt: 2.5 }}>
      <Typography variant="caption" color="text.secondary" sx={{ fontWeight: 700 }}>
        Example — same people, different order
      </Typography>
      <Box sx={{ display: 'flex', gap: 4, flexWrap: 'wrap', mt: 0.5 }}>
        {list('Less useful ordering', ['Good match', 'Good match', 'Excellent match'])}
        {list('More useful ordering', ['Excellent match', 'Good match', 'Good match'])}
      </Box>
    </Box>
  );
}

function BestApproach({ d }: { d: Dashboard }) {
  const r = d.rankingVsTraditional;
  const suitableTakeaway = d.suitable
    ? `Hybrid matching found ${d.suitable.counts.hybrid} suitable recommendations out of ${d.suitable.slots}, compared with ${d.suitable.counts.baseline} for traditional matching.`
    : null;
  const foundTakeaway = d.hybridMaxFound
    ? `Hybrid matching found the maximum possible number of suitable employees in ${d.hybridMaxFound.achieved} of ${d.hybridMaxFound.projects} projects.`
    : null;
  const rankingTakeaway = r
    ? `Hybrid matching improved ranking quality in ${r.better} of ${r.projects} projects${r.worse > 0 ? ` and was lower in ${r.worse}` : ''}.`
    : null;
  return (
    <Section id="eval-best" title="Which approach performed best?">
      <Stack spacing={2.5}>
        <Comparison
          id="eval-cmp-suitable"
          title="How many recommendations were suitable?"
          explanation={`Of the ${d.k === 5 ? 'five' : d.k} employees recommended for each project, how many were considered suitable?`}
          takeaway={suitableTakeaway}
        >
          <StrategyBars label="Suitable recommendations by approach" rows={rows(d.averages.suitable, 'suitable')} />
        </Comparison>
        <Comparison
          id="eval-cmp-found"
          title="How many suitable employees did we find?"
          explanation={`The share of suitable, eligible employees included in the top ${d.k === 5 ? 'five' : d.k} recommendations.`}
          takeaway={foundTakeaway}
        >
          <StrategyBars label="Suitable employees found by approach" rows={rows(d.averages.found, 'found')} />
          <ShortlistExample k={d.k} />
        </Comparison>
        <Comparison
          id="eval-cmp-ranking"
          title="Were the strongest matches listed first?"
          explanation="Measures how well the strongest matches are placed at the top of the recommendation list. Shown as a ranking-quality score out of 100."
          takeaway={rankingTakeaway}
        >
          <StrategyBars label="Ranking quality by approach" rows={rows(d.averages.ranking, 'ranking')} />
          <OrderingExample />
        </Comparison>
      </Stack>
    </Section>
  );
}

function ExampleEmployee({ name, work }: { name: string; work: string }) {
  return (
    <Paper variant="outlined" sx={{ p: 2, display: 'flex', gap: 1.5, alignItems: 'flex-start' }}>
      <Box sx={{ width: 44, height: 44, borderRadius: '50%', bgcolor: brand.tint, display: 'grid', placeItems: 'center', flexShrink: 0 }}>
        <PersonIcon sx={{ color: 'text.secondary' }} />
      </Box>
      <Box>
        <Typography component="h4" sx={{ fontWeight: 700 }}>
          {name}
        </Typography>
        <Typography variant="body2">Python</Typography>
        <Typography variant="body2">5 years of experience</Typography>
        <Typography variant="body2" color="text.secondary">
          Previous work: {work}
        </Typography>
      </Box>
    </Paper>
  );
}

function WhyHybrid({ d }: { d: Dashboard }) {
  const tie = d.tieAwareBaselineRanking;
  const hybrid = d.averages.ranking.hybrid;
  const outcome = compare(hybrid, tie);
  const tieTakeaway =
    outcome === 'improved'
      ? 'Hybrid matching still achieved better overall ranking quality after accounting for identical scores.'
      : outcome === 'unchanged'
        ? 'After accounting for identical scores, hybrid and traditional matching had the same overall ranking quality.'
        : outcome === 'worse'
          ? 'After accounting for identical scores, traditional matching had better overall ranking quality.'
          : null;
  return (
    <Section id="eval-why" title="Why hybrid matching helps">
      <Box component="figure" sx={{ m: 0 }}>
        <Typography variant="caption" component="figcaption" sx={{ fontWeight: 700, color: 'text.secondary', textTransform: 'uppercase', letterSpacing: 0.6 }}>
          Illustrative example — not an evaluation record
        </Typography>
        <Typography sx={{ fontWeight: 600, mb: 1.5 }}>Project: Building an online payment system</Typography>
        <Columns columns={2}>
          <ExampleEmployee name="Employee A" work="Data analytics" />
          <ExampleEmployee name="Employee B" work="Payment systems" />
        </Columns>
        <Columns columns={2}>
          <Box sx={{ mt: 2, p: 1.5, borderRadius: 1.5, bgcolor: 'background.default', borderLeft: `4px solid ${color('baseline')}` }}>
            <Typography variant="body2" sx={{ fontWeight: 700 }}>
              Traditional matching
            </Typography>
            <Typography variant="body2">Both employees may receive the same score.</Typography>
          </Box>
          <Box sx={{ mt: { xs: 0, md: 2 }, p: 1.5, borderRadius: 1.5, bgcolor: '#F0FDFA', borderLeft: `4px solid ${color('hybrid')}` }}>
            <Typography variant="body2" sx={{ fontWeight: 700 }}>
              Hybrid matching
            </Typography>
            <Typography variant="body2">Employee B may rank higher because their previous work is more closely related to the project.</Typography>
          </Box>
        </Columns>
      </Box>

      <Box component="article" aria-labelledby="eval-ties" sx={{ mt: 3 }}>
        <Typography id="eval-ties" variant="h6" component="h3" sx={{ fontWeight: 700 }}>
          Accounting for identical scores
        </Typography>
        <Typography variant="body2" color="text.secondary" sx={{ mb: 2 }}>
          Traditional matching sometimes gives employees identical scores. We also accounted for different possible orderings of those employees to make the
          comparison fairer.
        </Typography>
        <StrategyBars
          labelWidth={220}
          label="Ranking quality after accounting for identical scores"
          rows={[
            { label: 'Traditional, accounting for ties', color: color('baseline'), value: tie, display: formatScore(tie) },
            { label: 'Hybrid', color: color('hybrid'), value: hybrid, display: formatScore(hybrid) },
          ]}
        />
        {tieTakeaway && (
          <Typography variant="body2" sx={{ mt: 2, pl: 1.5, borderLeft: `3px solid ${color('hybrid')}`, fontWeight: 600 }}>
            {tieTakeaway}
          </Typography>
        )}
      </Box>
    </Section>
  );
}

function ByProject({ d }: { d: Dashboard }) {
  const [measure, setMeasure] = useState<MeasureKey>('ranking');
  const included = d.projects.filter((p) => p.included);
  const outcomes = included
    .map((p) => ({ p, o: compare(p.values.ranking.hybrid, p.values.ranking.baseline) }))
    .filter((x): x is { p: (typeof included)[number]; o: Outcome } => x.o !== null);
  const count = (o: Outcome) => outcomes.filter((x) => x.o === o).length;
  const improved = count('improved');
  const unchanged = count('unchanged');
  const worse = count('worse');
  const summary =
    worse === 0
      ? `Hybrid matching improved ranking quality in ${improved} project${improved === 1 ? '' : 's'} and matched traditional performance in the remaining ${unchanged}.`
      : `Hybrid matching improved ranking quality in ${improved}, matched traditional performance in ${unchanged} and was lower in ${worse} project${worse === 1 ? '' : 's'}.`;

  return (
    <Section id="eval-by-project" title="Results by project">
      <Typography variant="body2" color="text.secondary" sx={{ mb: 1.5 }}>
        Ranking quality, hybrid compared with traditional matching:
      </Typography>
      <Box component="ul" aria-label="Ranking quality by project, hybrid compared with traditional" sx={{ listStyle: 'none', p: 0, m: 0, display: 'flex', flexWrap: 'wrap', gap: 1 }}>
        {outcomes.map(({ p, o }) => (
          <OutcomeTile key={p.id} outcome={o} title={p.name} />
        ))}
      </Box>
      <Typography sx={{ mt: 1.5, fontWeight: 700 }}>
        {improved} Improved | {unchanged} Unchanged | {worse} Worse
      </Typography>
      <Typography variant="body2" color="text.secondary" sx={{ mt: 0.5, mb: 2.5 }}>
        {summary}
      </Typography>

      <Accordion disableGutters variant="outlined" slotProps={{ transition: { unmountOnExit: true } }}>
        <AccordionSummary expandIcon={<ChevronIcon />} aria-controls="eval-projects-content" id="eval-projects-header">
          <Typography sx={{ fontWeight: 600 }}>View individual project results</Typography>
        </AccordionSummary>
        <AccordionDetails id="eval-projects-content">
          <ToggleButtonGroup
            exclusive
            size="small"
            value={measure}
            onChange={(_, v: MeasureKey | null) => v && setMeasure(v)}
            aria-label="Measurement"
            sx={{ mb: 2.5, flexWrap: 'wrap' }}
          >
            {MEASURES.map((m) => (
              <ToggleButton key={m.key} value={m.key} sx={{ textTransform: 'none' }}>
                {m.label}
              </ToggleButton>
            ))}
          </ToggleButtonGroup>
          <Stack spacing={2}>
            {d.projects.map((p) => (
              <Box key={p.id} component="article" aria-label={p.name} sx={{ pb: 2, borderBottom: 1, borderColor: 'divider', '&:last-child': { borderBottom: 0, pb: 0 } }}>
                <Stack direction="row" sx={{ justifyContent: 'space-between', alignItems: 'center', flexWrap: 'wrap', gap: 1, mb: 1 }}>
                  <Typography component="h3" sx={{ fontWeight: 600 }}>
                    {p.name}
                  </Typography>
                  {p.included ? (
                    <OutcomeBadge outcome={compare(p.values[measure].hybrid, p.values[measure].baseline)} />
                  ) : (
                    <Typography variant="body2" color="text.secondary">
                      Not included in the results
                    </Typography>
                  )}
                </Stack>
                {p.included && <StrategyBars dense label={`${p.name}: ${MEASURES.find((m) => m.key === measure)!.label}`} rows={rows(p.values[measure], measure)} />}
              </Box>
            ))}
          </Stack>
        </AccordionDetails>
      </Accordion>
    </Section>
  );
}

function Conclusion({ d }: { d: Dashboard }) {
  const better =
    compare(d.averages.suitable.hybrid, d.averages.suitable.baseline) === 'improved' &&
    compare(d.averages.ranking.hybrid, d.averages.ranking.baseline) === 'improved' &&
    d.violations.count === 0;
  return (
    <Paper component="section" aria-label="Conclusion" elevation={0} sx={{ p: { xs: 2.5, md: 3.5 }, bgcolor: '#F0FDFA', border: `1px solid ${color('hybrid')}55` }}>
      <Typography sx={{ fontSize: '1.15rem', fontWeight: 600 }}>
        {better
          ? 'Combining traditional skill matching with AI produced more suitable recommendations and better ordering while preserving mandatory skill requirements in our fictional test scenarios.'
          : 'In our fictional test scenarios, combining traditional skill matching with AI gave mixed results; see the comparisons above for where it helped and where it did not.'}
      </Typography>
    </Paper>
  );
}
