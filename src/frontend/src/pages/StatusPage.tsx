import Alert from '@mui/material/Alert';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import CircularProgress from '@mui/material/CircularProgress';
import Paper from '@mui/material/Paper';
import Stack from '@mui/material/Stack';
import Table from '@mui/material/Table';
import TableBody from '@mui/material/TableBody';
import TableCell from '@mui/material/TableCell';
import TableHead from '@mui/material/TableHead';
import TableRow from '@mui/material/TableRow';
import Typography from '@mui/material/Typography';
import { useQuery } from '@tanstack/react-query';
import { fetchHealth, type HealthReport } from '../api/health';

type CheckState = 'pass' | 'warn' | 'fail' | 'info';

const stateLabel: Record<CheckState, string> = { pass: 'Available', warn: 'Limited', fail: 'Unavailable', info: 'Optional' };
const stateSymbol: Record<CheckState, string> = { pass: '✓', warn: '!', fail: '✕', info: 'i' };
const stateColor: Record<CheckState, string> = { pass: 'success.dark', warn: 'warning.dark', fail: 'error.main', info: 'info.dark' };

interface CheckRow {
  name: string;
  state: CheckState;
  detail: string;
}

type Readiness = 'ready' | 'partial' | 'unavailable';

const verdictText: Record<Readiness, { title: string; detail: string; severity: 'success' | 'warning' | 'error' }> = {
  ready: { title: 'Ready', detail: 'All core features are available.', severity: 'success' },
  partial: {
    title: 'Partly available',
    detail: 'Employees, projects and traditional matching work. AI-powered matching is limited until local AI is available; hybrid matching then shows traditional results instead.',
    severity: 'warning',
  },
  unavailable: { title: 'Not available', detail: 'The database is not ready, so the application cannot work normally.', severity: 'error' },
};

function databaseReady(r: HealthReport) {
  return r.database.reachable && r.database.vectorExtensionInstalled && r.database.pendingMigrations === 0;
}

function localAiReady(r: HealthReport) {
  return r.ollama.reachable && r.ollama.modelInstalled && r.ollama.digestMatches && r.embeddingVerification.status === 'ok';
}

function readiness(r: HealthReport): Readiness {
  if (!databaseReady(r)) return 'unavailable';
  return localAiReady(r) ? 'ready' : 'partial';
}

function rows(report: HealthReport): CheckRow[] {
  const { database: db, ollama, embeddingVerification: ev, claude } = report;
  const database: CheckRow = !db.reachable
    ? { name: 'Database', state: 'fail', detail: 'The database cannot be reached.' }
    : !db.vectorExtensionInstalled
      ? { name: 'Database', state: 'fail', detail: 'The database is reachable, but vector search is not installed.' }
      : db.pendingMigrations !== 0
        ? { name: 'Database', state: 'warn', detail: db.pendingMigrations === null ? 'Database updates could not be checked.' : `${db.pendingMigrations} database update(s) still need to be applied.` }
        : { name: 'Database', state: 'pass', detail: `PostgreSQL with vector search (pgvector ${db.vectorExtensionVersion ?? ''}); the database is up to date.` };

  const verified = ev.verifiedAt ? new Date(ev.verifiedAt).toLocaleString() : null;
  const localAi: CheckRow = !ollama.reachable
    ? { name: 'Local AI matching', state: 'warn', detail: 'The local AI service (Ollama) cannot be reached.' }
    : !ollama.modelInstalled
      ? { name: 'Local AI matching', state: 'warn', detail: `The embedding model ${ollama.model} is not installed.` }
      : !ollama.digestMatches
        ? { name: 'Local AI matching', state: 'warn', detail: `The installed ${ollama.model} is not the pinned version, so it is not used.` }
        : ev.status === 'pending'
          ? { name: 'Local AI matching', state: 'warn', detail: 'The startup model check has not finished yet.' }
          : ev.status === 'failed'
            ? { name: 'Local AI matching', state: 'warn', detail: 'The startup model check failed.' }
            : {
                name: 'Local AI matching',
                state: 'pass',
                detail: `${ollama.model} (pinned version, ${ev.dimensions ?? ev.expectedDimensions} dimensions). Model checked when the service started${verified ? ` (${verified})` : ''}.`,
              };

  const claudeRow: CheckRow = {
    name: 'AI skill extraction (Claude)',
    state: 'info',
    detail: claude.configured
      ? `An API key is configured${claude.model ? ` for ${claude.model}` : ''}. It has not been tested here; no request was made.`
      : 'Not configured. Skill extraction suggestions are unavailable; everything else works.',
  };

  return [database, localAi, claudeRow];
}

export function StatusPage() {
  const health = useQuery({ queryKey: ['health'], queryFn: ({ signal }) => fetchHealth(signal), retry: false });
  const verdict = health.data ? verdictText[readiness(health.data)] : null;

  return (
    <Stack spacing={3}>
      <Typography variant="h4" component="h1">
        System status
      </Typography>
      <Typography color="text.secondary">
        Checks run when this page opens and when you select Refresh. They never generate embeddings or call Claude; local AI matching shows the result
        of the model check made when the service started.
      </Typography>

      {health.isPending && (
        <Stack direction="row" spacing={2} sx={{ alignItems: 'center' }} role="status">
          <CircularProgress size={20} aria-hidden />
          <Typography>Checking the application…</Typography>
        </Stack>
      )}

      {health.isError && (
        <Alert
          severity="error"
          action={
            <Button color="inherit" size="small" onClick={() => void health.refetch()}>
              Retry
            </Button>
          }
        >
          The application service isn’t responding. Check that it is running, then try again.
        </Alert>
      )}

      {health.data && verdict && (
        <Paper variant="outlined">
          <Stack direction={{ xs: 'column', sm: 'row' }} spacing={2} sx={{ p: 2, alignItems: { sm: 'center' }, justifyContent: 'space-between' }}>
            <Alert severity={verdict.severity} variant="outlined" sx={{ flex: 1 }}>
              <Typography component="h2" sx={{ fontWeight: 700 }} data-testid="overall-status">
                {verdict.title}
              </Typography>
              <Typography variant="body2">{verdict.detail}</Typography>
            </Alert>
            <Box>
              <Button variant="outlined" onClick={() => void health.refetch()} disabled={health.isFetching}>
                Refresh
              </Button>
            </Box>
          </Stack>
          <Box sx={{ overflowX: 'auto' }}>
            <Table size="small" aria-label="Health checks">
              <TableHead>
                <TableRow>
                  <TableCell component="th" scope="col">Service</TableCell>
                  <TableCell component="th" scope="col">State</TableCell>
                  <TableCell component="th" scope="col">Detail</TableCell>
                </TableRow>
              </TableHead>
              <TableBody>
                {rows(health.data).map((row) => (
                  <TableRow key={row.name}>
                    <TableCell component="th" scope="row">{row.name}</TableCell>
                    <TableCell sx={{ color: stateColor[row.state], fontWeight: 600, whiteSpace: 'nowrap' }}>
                      <span aria-hidden>{stateSymbol[row.state]} </span>
                      {stateLabel[row.state]}
                    </TableCell>
                    <TableCell>{row.detail}</TableCell>
                  </TableRow>
                ))}
              </TableBody>
            </Table>
          </Box>
        </Paper>
      )}
    </Stack>
  );
}
