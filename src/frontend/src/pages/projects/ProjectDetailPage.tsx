import Alert from '@mui/material/Alert';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import Chip from '@mui/material/Chip';
import Paper from '@mui/material/Paper';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { useState } from 'react';
import { Link as RouterLink, useNavigate, useParams } from 'react-router';
import { errorMessage } from '../../api/client';
import { useArchiveProject, useProject } from '../../api/projects';
import { ConfirmArchiveDialog } from '../../components/ConfirmArchiveDialog';
import { Flash } from '../../components/Flash';
import { ErrorState, LoadingState } from '../../components/QueryState';
import { isDemoMode } from '../../config';

export function ProjectDetailPage() {
  const { id } = useParams();
  const navigate = useNavigate();
  const query = useProject(id);
  const archive = useArchiveProject();
  const [confirming, setConfirming] = useState(false);

  if (query.isPending) {
    return <LoadingState label="Loading project…" />;
  }
  if (query.isError) {
    return <ErrorState title="Could not load this project." error={query.error} onRetry={() => void query.refetch()} />;
  }

  const p = query.data;
  const required = p.skills.filter((s) => s.kind === 'Required');
  const preferred = p.skills.filter((s) => s.kind === 'Preferred');
  return (
    <Stack spacing={3}>
      <Flash />
      <Button component={RouterLink} to="/projects" sx={{ alignSelf: 'flex-start' }}>
        ← Back to projects
      </Button>
      {p.archivedAt && <Alert severity="info">This project is archived and excluded from lists and matching.</Alert>}
      <Stack direction={{ xs: 'column', sm: 'row' }} spacing={2} sx={{ justifyContent: 'space-between' }}>
        <div>
          <Typography variant="h4" component="h1">
            {p.name}
          </Typography>
          <Typography color="text.secondary">
            {p.status}
            {p.startDate ? ` · ${p.startDate}` : ''}
            {p.endDate ? ` → ${p.endDate}` : ''}
          </Typography>
        </div>
        {!p.archivedAt && !isDemoMode() && (
          <Stack direction="row" spacing={1} sx={{ alignItems: 'flex-start' }}>
            <Button variant="contained" component={RouterLink} to={`/projects/${p.id}/edit`}>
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
        <Typography variant="h6" component="h2" gutterBottom>
          Description
        </Typography>
        <Typography sx={{ whiteSpace: 'pre-wrap' }}>{p.description}</Typography>
      </Paper>

      <Paper variant="outlined" sx={{ p: 3 }}>
        <Typography variant="h6" component="h2" gutterBottom>
          Eligibility requirements
        </Typography>
        <Typography>
          <strong>Minimum total years:</strong> {p.minimumYears && p.minimumYears > 0 ? p.minimumYears : 'No minimum'} ·{' '}
          <strong>Availability required:</strong> {p.availabilityRequired ? 'Yes (only Available employees)' : 'No'}
        </Typography>
        {required.length === 0 && (
          <Alert severity="info" sx={{ mt: 2 }}>
            No required skills: every active employee passes the skill gate.
          </Alert>
        )}
        <Typography variant="subtitle1" component="h3" sx={{ mt: 2 }}>
          Required skills
        </Typography>
        <Box sx={{ display: 'flex', gap: 1, flexWrap: 'wrap' }}>
          {required.length === 0 ? <Typography color="text.secondary">None</Typography> : required.map((s) => <Chip key={s.skillId} color="primary" label={s.skillName} />)}
        </Box>
        <Typography variant="subtitle1" component="h3" sx={{ mt: 2 }}>
          Preferred skills
        </Typography>
        <Box sx={{ display: 'flex', gap: 1, flexWrap: 'wrap' }}>
          {preferred.length === 0 ? <Typography color="text.secondary">None</Typography> : preferred.map((s) => <Chip key={s.skillId} label={s.skillName} />)}
        </Box>
      </Paper>

      {!p.archivedAt && (
        <Button variant="outlined" component={RouterLink} to={`/compare?projectId=${p.id}`} sx={{ alignSelf: 'flex-start' }}>
          Compare matches for this project
        </Button>
      )}

      <ConfirmArchiveDialog
        open={confirming}
        entityLabel="project"
        name={p.name}
        busy={archive.isPending}
        onCancel={() => setConfirming(false)}
        onConfirm={() =>
          archive.mutate(p.id, {
            onSuccess: () => navigate('/projects', { state: { notice: `${p.name} was archived.` } }),
            onSettled: () => setConfirming(false),
          })
        }
      />
    </Stack>
  );
}
