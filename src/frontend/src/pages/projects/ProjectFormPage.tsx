import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { useNavigate, useParams } from 'react-router';
import { useProject, useSaveProject } from '../../api/projects';
import { ProjectForm, emptyProject, projectToValues } from '../../components/ProjectForm';
import { ErrorState, LoadingState } from '../../components/QueryState';

export function ProjectFormPage() {
  const { id } = useParams();
  const navigate = useNavigate();
  const existing = useProject(id);
  const save = useSaveProject(id);
  const editing = Boolean(id);

  if (editing && existing.isPending) {
    return <LoadingState label="Loading project…" />;
  }
  if (editing && existing.isError) {
    return <ErrorState title="Could not load this project." error={existing.error} onRetry={() => void existing.refetch()} />;
  }

  const initial = editing && existing.data ? projectToValues(existing.data) : emptyProject;
  return (
    <Stack spacing={3}>
      <Typography variant="h4" component="h1">
        {editing ? `Edit ${existing.data?.name}` : 'Add project'}
      </Typography>
      <ProjectForm
        key={existing.data?.updatedAt ?? 'new'}
        initial={initial}
        submitLabel={editing ? 'Save changes' : 'Create project'}
        saving={save.isPending}
        error={save.error}
        onCancel={() => navigate(editing ? `/projects/${id}` : '/projects')}
        onSubmit={(input) =>
          save.mutate(input, {
            onSuccess: (saved) => navigate(`/projects/${saved.id}`, { state: { notice: editing ? 'Changes saved.' : 'Project created.' } }),
          })
        }
      />
    </Stack>
  );
}
