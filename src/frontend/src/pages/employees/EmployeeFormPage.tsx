import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { useNavigate, useParams } from 'react-router';
import { useEmployee, useSaveEmployee } from '../../api/employees';
import { EmployeeForm, emptyEmployee, employeeToValues } from '../../components/EmployeeForm';
import { ErrorState, LoadingState } from '../../components/QueryState';

export function EmployeeFormPage() {
  const { id } = useParams();
  const navigate = useNavigate();
  const existing = useEmployee(id);
  const save = useSaveEmployee(id);
  const editing = Boolean(id);

  if (editing && existing.isPending) {
    return <LoadingState label="Loading employee…" />;
  }
  if (editing && existing.isError) {
    return <ErrorState title="Could not load this employee." error={existing.error} onRetry={() => void existing.refetch()} />;
  }

  const initial = editing && existing.data ? employeeToValues(existing.data) : emptyEmployee;
  return (
    <Stack spacing={3}>
      <Typography variant="h4" component="h1">
        {editing ? `Edit ${existing.data?.displayName}` : 'Add employee'}
      </Typography>
      <EmployeeForm
        key={existing.data?.updatedAt ?? 'new'}
        initial={initial}
        submitLabel={editing ? 'Save changes' : 'Create employee'}
        saving={save.isPending}
        error={save.error}
        onCancel={() => navigate(editing ? `/employees/${id}` : '/employees')}
        onSubmit={(input) =>
          save.mutate(input, {
            onSuccess: (saved) => navigate(`/employees/${saved.id}`, { state: { notice: editing ? 'Changes saved.' : 'Employee created.' } }),
          })
        }
      />
    </Stack>
  );
}
