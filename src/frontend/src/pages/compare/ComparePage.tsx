import Alert from '@mui/material/Alert';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import Chip from '@mui/material/Chip';
import FormControlLabel from '@mui/material/FormControlLabel';
import Paper from '@mui/material/Paper';
import Stack from '@mui/material/Stack';
import Switch from '@mui/material/Switch';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import { useQuery } from '@tanstack/react-query';
import { useState } from 'react';
import { useSearchParams } from 'react-router';
import { ApiError, apiFetch, errorMessage, type PagedResult } from '../../api/client';
import { useMatchOptions, useMatchRun, type MatchOptions, type MatchResponse } from '../../api/matches';
import { useProject, type ProjectListItem } from '../../api/projects';
import { MatchSummary, StrategyResultsColumn } from '../../components/matching/StrategyResultsColumn';
import { ErrorState, LoadingState } from '../../components/QueryState';

const RESERVED_PROJECT_MESSAGE = 'This project is reserved for evaluation and can’t be used for matching.';

const TOP_K_CHOICES = [5, 10, 20];

/** All non-archived projects, any status (matching accepts Draft, Active and Completed; only archived is refused). */
function useMatchableProjects() {
  return useQuery({
    queryKey: ['projects', 'matchable'],
    queryFn: async ({ signal }) => {
      const items: ProjectListItem[] = [];
      for (let page = 1; ; page += 1) {
        const result = await apiFetch<PagedResult<ProjectListItem>>(`/api/projects?page=${page}&pageSize=100`, { signal });
        items.push(...result.items);
        if (items.length >= result.total || result.items.length === 0) {
          return items;
        }
      }
    },
  });
}

function RequirementsSummary({ projectId }: { projectId: string }) {
  const query = useProject(projectId);
  if (query.isPending) {
    return <LoadingState label="Loading project requirements…" />;
  }
  if (query.isError) {
    return <ErrorState title="Could not load the project requirements." error={query.error} onRetry={() => void query.refetch()} />;
  }
  const p = query.data;
  const required = p.skills.filter((s) => s.kind === 'Required');
  const preferred = p.skills.filter((s) => s.kind === 'Preferred');
  return (
    <Paper variant="outlined" sx={{ p: 2 }} component="section" aria-label="Project requirements">
      <Typography variant="subtitle1" component="h2" gutterBottom>
        Confirmed requirements · {p.status}
      </Typography>
      <Stack spacing={1}>
        <Box sx={{ display: 'flex', gap: 1, flexWrap: 'wrap', alignItems: 'center' }}>
          <Typography variant="body2" sx={{ minWidth: 80 }}>
            Required:
          </Typography>
          {required.length === 0 ? <Typography variant="body2">None</Typography> : required.map((s) => <Chip key={s.skillId} size="small" color="primary" label={s.skillName} />)}
        </Box>
        <Box sx={{ display: 'flex', gap: 1, flexWrap: 'wrap', alignItems: 'center' }}>
          <Typography variant="body2" sx={{ minWidth: 80 }}>
            Preferred:
          </Typography>
          {preferred.length === 0 ? <Typography variant="body2">None</Typography> : preferred.map((s) => <Chip key={s.skillId} size="small" label={s.skillName} />)}
        </Box>
        <Typography variant="body2">
          Minimum total years: {p.minimumYears && p.minimumYears > 0 ? p.minimumYears : 'No minimum (experience target 5 years)'} · Availability
          required: {p.availabilityRequired ? 'Yes (only Available employees)' : 'No'}
        </Typography>
        {required.length === 0 && <Alert severity="warning">No required skills: every active employee passes the skill gate.</Alert>}
      </Stack>
    </Paper>
  );
}

function StrategyNotes({ options }: { options: MatchOptions }) {
  const e = options.embedding;
  return (
    <Typography variant="body2" color="text.secondary">
      Runs traditional ({options.scoringVersion}) and hybrid matching side by side on the same eligible employees
      {e ? `; hybrid = ${e.structuredWeight} × traditional + ${(1 - e.structuredWeight).toFixed(2)} × AI-powered (fixed). Embeddings: ${e.model}, ${e.templateVersion}, ${e.dimensions} dims, startup verification ${e.verificationStatus}.` : '.'}
    </Typography>
  );
}

function FallbackBanner({ response }: { response: MatchResponse }) {
  const failures = response.embedding?.failures ?? [];
  const categories = [...new Set(failures.map((f) => f.category))].join(', ');
  return (
    <Alert severity="warning" role="alert">
      <strong>AI-powered and hybrid rankings are unavailable for this run.</strong> {failures.length} embedding(s) could not be completed
      {categories ? ` (${categories})` : ''}. Only traditional matching results are shown; they are not presented as hybrid results. Traditional matching does not
      need Ollama.
    </Alert>
  );
}

function CompareResults({ response, showSemantic }: { response: MatchResponse; showSemantic: boolean }) {
  const columns = response.columns;
  if (!columns) {
    return <Alert severity="error">Unexpected response: no comparison columns.</Alert>;
  }
  const baselineDisplayed = new Map(columns.baseline.results.map((r) => [r.employeeId, r.rank]));
  const common = { config: response.config, excludedCount: response.excludedCount };
  return (
    <Stack spacing={2}>
      <MatchSummary response={response} />
      {response.status === 'semanticUnavailable' && <FallbackBanner response={response} />}
      <Box
        sx={{
          display: 'grid',
          gap: 3,
          alignItems: 'start',
          gridTemplateColumns: { xs: '1fr', md: showSemantic ? '1fr 1fr 1fr' : '1fr 1fr' },
        }}
      >
        <StrategyResultsColumn strategy="baseline" status={columns.baseline.status} warnings={columns.baseline.warnings} results={columns.baseline.results} {...common} />
        <StrategyResultsColumn
          strategy="hybrid"
          status={columns.hybrid.status}
          warnings={columns.hybrid.warnings}
          results={columns.hybrid.results}
          baselineDisplayed={baselineDisplayed}
          {...common}
        />
        {showSemantic && (
          <StrategyResultsColumn
            strategy="semantic"
            status={columns.semantic.status}
            warnings={columns.semantic.warnings}
            results={columns.semantic.results}
            baselineDisplayed={baselineDisplayed}
            {...common}
          />
        )}
      </Box>
    </Stack>
  );
}

export function ComparePage() {
  const [params, setParams] = useSearchParams();
  const projectId = params.get('projectId') ?? '';
  const topK = Number(params.get('topK') ?? 5);
  const options = useMatchOptions();
  const projects = useMatchableProjects();
  const { state, run, clear } = useMatchRun();
  const [showSemantic, setShowSemantic] = useState(false);

  const locked = new Set(options.data?.heldOutGuard.lockedProjectIds ?? []);
  const guardInvalid = options.data?.heldOutGuard.status === 'invalid';
  const selectedLocked = projectId !== '' && locked.has(projectId);

  const select = (next: { projectId?: string; topK?: number }) => {
    clear(); // results always belong to the current selection
    const updated = new URLSearchParams(params);
    if (next.projectId !== undefined) {
      if (next.projectId) {
        updated.set('projectId', next.projectId);
      } else {
        updated.delete('projectId');
      }
    }
    if (next.topK !== undefined) {
      updated.set('topK', String(next.topK));
    }
    setParams(updated, { replace: true });
  };

  return (
    <Stack spacing={3}>
      <div>
        <Typography variant="h4" component="h1">
          Compare matches
        </Typography>
        <Typography color="text.secondary">
          Compare traditional and hybrid matching for one project.
        </Typography>
      </div>

      {options.isError && <ErrorState title="Could not load matching options." error={options.error} onRetry={() => void options.refetch()} />}
      {guardInvalid && (
        <Alert severity="error">
          Matching is unavailable: the list of projects reserved for testing could not be loaded, so all matching is refused. Check the API log.
        </Alert>
      )}
      {projects.isError && <ErrorState title="Could not load projects." error={projects.error} onRetry={() => void projects.refetch()} />}

      <Paper variant="outlined" sx={{ p: 2 }}>
        <Stack direction={{ xs: 'column', md: 'row' }} spacing={2} sx={{ alignItems: { md: 'flex-start' } }}>
          <TextField
            select
            label="Project"
            value={projectId}
            onChange={(e) => select({ projectId: e.target.value })}
            slotProps={{ select: { native: true }, inputLabel: { shrink: true } }}
            sx={{ minWidth: { md: 360 }, width: { xs: '100%', md: 'auto' } }}
            disabled={projects.isPending}
            helperText={locked.size > 0 ? 'Projects reserved for testing can’t be used for matching.' : undefined}
          >
            <option value="">{projects.isPending ? 'Loading projects…' : 'Select a project'}</option>
            {(projects.data ?? []).map((p) => (
              <option key={p.id} value={p.id} disabled={locked.has(p.id)}>
                {p.name} ({p.status}){locked.has(p.id) ? ' — reserved for testing' : ''}
              </option>
            ))}
          </TextField>
          <TextField
            select
            label="Show top"
            value={topK}
            onChange={(e) => select({ topK: Number(e.target.value) })}
            slotProps={{ select: { native: true } }}
            sx={{ width: 120 }}
          >
            {TOP_K_CHOICES.map((k) => (
              <option key={k} value={k}>
                {k}
              </option>
            ))}
          </TextField>
          <Button
            variant="contained"
            size="large"
            disabled={!projectId || selectedLocked || guardInvalid || !options.isSuccess || state.status === 'pending'}
            onClick={() => run({ projectId, strategy: 'compare', topK })}
          >
            Run matching
          </Button>
        </Stack>
        {options.data && (
          <Box sx={{ mt: 1 }}>
            <StrategyNotes options={options.data} />
          </Box>
        )}
        <FormControlLabel
          sx={{ mt: 1 }}
          control={<Switch checked={showSemantic} onChange={(e) => setShowSemantic(e.target.checked)} />}
          label="Show AI-powered matching column"
        />
      </Paper>

      {projectId && !selectedLocked && <RequirementsSummary projectId={projectId} />}
      {selectedLocked && <Alert severity="info">{RESERVED_PROJECT_MESSAGE}</Alert>}

      {state.status === 'idle' && projectId && !selectedLocked && (
        <Typography color="text.secondary">Select “Run matching” to rank candidates. Nothing runs automatically.</Typography>
      )}
      {state.status === 'pending' && (
        <LoadingState label="Running matching… The first run for a project may generate local embeddings, which can take several seconds." />
      )}
      {state.status === 'error' &&
        (state.error instanceof ApiError && state.error.status === 409 ? (
          <Alert severity="info">{state.error.code === 'heldOutProjectLocked' ? RESERVED_PROJECT_MESSAGE : errorMessage(state.error)}</Alert>
        ) : (
          <ErrorState title="Matching failed." error={state.error} onRetry={() => run(state.request)} />
        ))}
      {state.status === 'success' && state.data.projectId === projectId && state.request.topK === topK && (
        <CompareResults response={state.data} showSemantic={showSemantic} />
      )}
    </Stack>
  );
}
