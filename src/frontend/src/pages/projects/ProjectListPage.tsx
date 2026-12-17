import Button from '@mui/material/Button';
import Link from '@mui/material/Link';
import MenuItem from '@mui/material/MenuItem';
import Paper from '@mui/material/Paper';
import Stack from '@mui/material/Stack';
import Table from '@mui/material/Table';
import TableBody from '@mui/material/TableBody';
import TableCell from '@mui/material/TableCell';
import TableContainer from '@mui/material/TableContainer';
import TableHead from '@mui/material/TableHead';
import TablePagination from '@mui/material/TablePagination';
import TableRow from '@mui/material/TableRow';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import { useState } from 'react';
import { Link as RouterLink } from 'react-router';
import { projectStatusValues } from '../../api/limits';
import { useProjects } from '../../api/projects';
import { DemoNotice } from '../../components/DemoNotice';
import { Flash } from '../../components/Flash';
import { EmptyState, ErrorState, LoadingState } from '../../components/QueryState';
import { isDemoMode } from '../../config';
import { useDebouncedValue } from '../../hooks/useDebouncedValue';

export function ProjectListPage() {
  const [search, setSearch] = useState('');
  const [status, setStatus] = useState('');
  const [page, setPage] = useState(0);
  const [pageSize, setPageSize] = useState(25);
  const q = useDebouncedValue(search.trim(), 300);
  const query = useProjects({ q, status, page: page + 1, pageSize });

  return (
    <Stack spacing={3}>
      <Flash />
      <Stack direction="row" sx={{ justifyContent: 'space-between', alignItems: 'center' }}>
        <Typography variant="h4" component="h1">
          Projects
        </Typography>
        {!isDemoMode() && (
          <Button variant="contained" component={RouterLink} to="/projects/new">
            Add project
          </Button>
        )}
      </Stack>
      <DemoNotice />
      <Paper variant="outlined" sx={{ p: 2 }}>
        <Stack direction={{ xs: 'column', md: 'row' }} spacing={2}>
          <TextField
            label="Search name or description"
            value={search}
            onChange={(e) => {
              setSearch(e.target.value);
              setPage(0);
            }}
            sx={{ flex: 2 }}
          />
          <TextField
            select
            label="Status"
            value={status}
            onChange={(e) => {
              setStatus(e.target.value);
              setPage(0);
            }}
            sx={{ minWidth: 180 }}
          >
            <MenuItem value="">Any</MenuItem>
            {projectStatusValues.map((s) => (
              <MenuItem key={s} value={s}>
                {s}
              </MenuItem>
            ))}
          </TextField>
        </Stack>
      </Paper>

      {query.isPending ? (
        <LoadingState label="Loading projects…" />
      ) : query.isError ? (
        <ErrorState title="Could not load projects." error={query.error} onRetry={() => void query.refetch()} />
      ) : query.data.total === 0 ? (
        <EmptyState>{q || status ? 'No projects match these filters.' : 'No projects yet. Seed the synthetic dataset or add one.'}</EmptyState>
      ) : (
        <Paper variant="outlined">
          <TableContainer>
            <Table aria-label="Projects">
              <TableHead>
                <TableRow>
                  <TableCell>Name</TableCell>
                  <TableCell>Status</TableCell>
                  <TableCell>Required skills</TableCell>
                  <TableCell>Preferred skills</TableCell>
                  <TableCell>Min. years</TableCell>
                  <TableCell>Availability required</TableCell>
                </TableRow>
              </TableHead>
              <TableBody>
                {query.data.items.map((p) => (
                  <TableRow key={p.id} hover>
                    <TableCell>
                      <Link component={RouterLink} to={`/projects/${p.id}`}>
                        {p.name}
                      </Link>
                    </TableCell>
                    <TableCell>{p.status}</TableCell>
                    <TableCell>{p.requiredSkills.join(', ') || 'None'}</TableCell>
                    <TableCell>{p.preferredSkills.join(', ') || 'None'}</TableCell>
                    <TableCell>{p.minimumYears ?? '—'}</TableCell>
                    <TableCell>{p.availabilityRequired ? 'Yes' : 'No'}</TableCell>
                  </TableRow>
                ))}
              </TableBody>
            </Table>
          </TableContainer>
          <TablePagination
            component="div"
            count={query.data.total}
            page={page}
            rowsPerPage={pageSize}
            rowsPerPageOptions={[10, 25, 50, 100]}
            onPageChange={(_, p) => setPage(p)}
            onRowsPerPageChange={(e) => {
              setPageSize(Number(e.target.value));
              setPage(0);
            }}
          />
        </Paper>
      )}
    </Stack>
  );
}
