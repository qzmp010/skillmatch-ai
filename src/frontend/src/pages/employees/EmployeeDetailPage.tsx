import Box from '@mui/material/Box';
import Alert from '@mui/material/Alert';
import Button from '@mui/material/Button';
import Divider from '@mui/material/Divider';
import Paper from '@mui/material/Paper';
import Stack from '@mui/material/Stack';
import Table from '@mui/material/Table';
import TableBody from '@mui/material/TableBody';
import TableCell from '@mui/material/TableCell';
import TableHead from '@mui/material/TableHead';
import TableRow from '@mui/material/TableRow';
import Typography from '@mui/material/Typography';
import { useState } from 'react';
import { Link as RouterLink, useNavigate, useParams } from 'react-router';
import { errorMessage } from '../../api/client';
import { useArchiveEmployee, useEmployee } from '../../api/employees';
import { ConfirmArchiveDialog } from '../../components/ConfirmArchiveDialog';
import { Flash } from '../../components/Flash';
import { ErrorState, LoadingState } from '../../components/QueryState';
import { isDemoMode } from '../../config';

export function EmployeeDetailPage() {
  const { id } = useParams();
  const navigate = useNavigate();
  const query = useEmployee(id);
  const archive = useArchiveEmployee();
  const [confirming, setConfirming] = useState(false);

  if (query.isPending) {
    return <LoadingState label="Loading employee…" />;
  }
  if (query.isError) {
    return <ErrorState title="Could not load this employee." error={query.error} onRetry={() => void query.refetch()} />;
  }

  const e = query.data;
  return (
    <Stack spacing={3}>
      <Flash />
      <Button component={RouterLink} to="/employees" sx={{ alignSelf: 'flex-start' }}>
        ← Back to employees
      </Button>
      {e.archivedAt && <Alert severity="info">This employee is archived and excluded from lists and matching.</Alert>}
      <Stack direction={{ xs: 'column', sm: 'row' }} spacing={2} sx={{ justifyContent: 'space-between' }}>
        <div>
          <Typography variant="h4" component="h1">
            {e.displayName}
          </Typography>
          <Typography color="text.secondary">
            {e.title}
            {e.department ? ` · ${e.department}` : ''}
          </Typography>
        </div>
        {!e.archivedAt && !isDemoMode() && (
          <Stack direction="row" spacing={1} sx={{ alignItems: 'flex-start' }}>
            <Button variant="contained" component={RouterLink} to={`/employees/${e.id}/edit`}>
              Edit
            </Button>
            <Button color="error" variant="outlined" onClick={() => setConfirming(true)}>
              Archive
            </Button>
          </Stack>
        )}
      </Stack>
      {archive.isError && <Alert severity="error">Archive failed: {errorMessage(archive.error)}</Alert>}

      <Paper variant="outlined" sx={{ p: 3 }}>
        <Stack spacing={2}>
          <Typography>
            <strong>Total experience:</strong> {e.totalYears === null ? 'Not stated' : `${e.totalYears} years`} ·{' '}
            <strong>Availability:</strong> {e.availability}
          </Typography>
          <Divider />
          <Typography variant="h6" component="h2">
            Summary
          </Typography>
          <Typography sx={{ whiteSpace: 'pre-wrap' }}>{e.summary || '—'}</Typography>
          <Typography variant="h6" component="h2">
            Experience
          </Typography>
          <Typography sx={{ whiteSpace: 'pre-wrap' }}>{e.experienceText || '—'}</Typography>
        </Stack>
      </Paper>

      <Paper variant="outlined" sx={{ p: 3 }}>
        <Typography variant="h6" component="h2" gutterBottom>
          Confirmed skills
        </Typography>
        {e.skills.length === 0 ? (
          <Typography color="text.secondary">No skills recorded.</Typography>
        ) : (
          <Box sx={{ overflowX: 'auto' }}>
            <Table size="small" aria-label="Confirmed skills">
              <TableHead>
                <TableRow>
                  <TableCell>Skill</TableCell>
                  <TableCell>Proficiency</TableCell>
                  <TableCell>Years</TableCell>
                  <TableCell>Evidence</TableCell>
                </TableRow>
              </TableHead>
              <TableBody>
                {e.skills.map((s) => (
                  <TableRow key={s.skillId}>
                    <TableCell>{s.skillName}</TableCell>
                    <TableCell>{s.proficiency === null ? 'Not stated' : `${s.proficiency} / 4`}</TableCell>
                    <TableCell>{s.years === null ? 'Not stated' : s.years}</TableCell>
                    <TableCell>{s.evidence ?? '—'}</TableCell>
                  </TableRow>
                ))}
              </TableBody>
            </Table>
          </Box>
        )}
      </Paper>

      <Paper variant="outlined" sx={{ p: 3 }}>
        <Typography variant="h6" component="h2" gutterBottom>
          Certifications
        </Typography>
        {e.certifications.length === 0 ? (
          <Typography color="text.secondary">None recorded.</Typography>
        ) : (
          <ul>
            {e.certifications.map((c, i) => (
              <li key={i}>
                {c.name}
                {c.issuer ? ` — ${c.issuer}` : ''}
                {c.year ? ` (${c.year})` : ''}
              </li>
            ))}
          </ul>
        )}
      </Paper>

      <ConfirmArchiveDialog
        open={confirming}
        entityLabel="employee"
        name={e.displayName}
        busy={archive.isPending}
        onCancel={() => setConfirming(false)}
        onConfirm={() =>
          archive.mutate(e.id, {
            onSuccess: () => navigate('/employees', { state: { notice: `${e.displayName} was archived.` } }),
            onSettled: () => setConfirming(false),
          })
        }
      />
    </Stack>
  );
}
