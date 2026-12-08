import Alert from '@mui/material/Alert';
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

const stateLabel: Record<CheckState, string> = { pass: 'OK', warn: 'Warning', fail: 'Failed', info: 'Info' };
const stateSymbol: Record<CheckState, string> = { pass: '✓', warn: '!', fail: '✕', info: 'i' };
const stateColor: Record<CheckState, string> = {
  pass: 'success.main',
  warn: 'warning.dark',
  fail: 'error.main',
  info: 'info.main',
};

interface CheckRow {
  name: string;
  state: CheckState;
  detail: string;
}

function rows(report: HealthReport): CheckRow[] {
  const { database: db, ollama, embeddingVerification: ev, claude } = report;
  return [
    {
      name: 'Database',
      state: db.reachable ? 'pass' : 'fail',
      detail: db.reachable ? 'PostgreSQL reachable' : `Unreachable (${db.errorCategory ?? 'unknown error'})`,
    },
    {
      name: 'pgvector extension',
      state: db.vectorExtensionInstalled ? 'pass' : db.reachable ? 'warn' : 'fail',
      detail: db.vectorExtensionInstalled ? `Installed (v${db.vectorExtensionVersion})` : 'Not installed — run migrations',
    },
    {
      name: 'Migrations',
      state: db.pendingMigrations === 0 ? 'pass' : db.reachable ? 'warn' : 'fail',
      detail: db.pendingMigrations === null ? 'Unknown' : `${db.pendingMigrations} pending`,
    },
    {
      name: 'Ollama',
      state: ollama.reachable && ollama.modelInstalled && ollama.digestMatches ? 'pass' : 'warn',
      detail: !ollama.reachable
        ? `Unreachable (${ollama.errorCategory ?? 'unknown error'})`
        : !ollama.modelInstalled
          ? `${ollama.model} not installed`
          : ollama.digestMatches
            ? `${ollama.model}, digest matches pinned configuration`
            : `${ollama.model}, digest does NOT match pinned configuration`,
    },
    {
      name: 'Embedding verification (cached)',
      state: ev.status === 'ok' ? 'pass' : ev.status === 'pending' ? 'warn' : 'fail',
      detail:
        ev.status === 'ok'
          ? `${ev.dimensions} dimensions, verified ${ev.verifiedAt ? new Date(ev.verifiedAt).toLocaleString() : ''}`
          : ev.status === 'pending'
            ? 'Startup probe not finished yet'
            : `Failed (${ev.errorCategory ?? 'unknown error'})`,
    },
    {
      name: 'Claude API',
      state: 'info',
      detail: claude.configured
        ? `Key configured${claude.model ? `, model ${claude.model}` : ', model not set'} (no call made)`
        : 'Not configured (no call made)',
    },
  ];
}

export function StatusPage() {
  const health = useQuery({ queryKey: ['health'], queryFn: ({ signal }) => fetchHealth(signal), retry: false });

  return (
    <Stack spacing={3}>
      <Typography variant="h4" component="h1">
        System Status
      </Typography>
      <Typography color="text.secondary">
        Backend connectivity check. Polling uses cheap checks only; the embedding verification is a cached
        startup probe.
      </Typography>

      {health.isPending && (
        <Stack direction="row" spacing={2} sx={{ alignItems: 'center' }} role="status">
          <CircularProgress size={20} aria-hidden />
          <Typography>Checking backend…</Typography>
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
          Backend unreachable. Start the API on 127.0.0.1:5080 (see README). ({health.error.message})
        </Alert>
      )}

      {health.data && (
        <Paper variant="outlined">
          <Stack direction="row" spacing={2} sx={{ p: 2, alignItems: 'center', justifyContent: 'space-between' }}>
            <Typography variant="h6" component="h2">
              Overall: <span data-testid="overall-status">{health.data.status}</span>
            </Typography>
            <Button variant="outlined" onClick={() => void health.refetch()} disabled={health.isFetching}>
              Refresh
            </Button>
          </Stack>
          <Table size="small" aria-label="Health checks">
            <TableHead>
              <TableRow>
                <TableCell component="th" scope="col">Check</TableCell>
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
        </Paper>
      )}
    </Stack>
  );
}
