import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import Chip from '@mui/material/Chip';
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
import { useEmployees } from '../../api/employees';
import { availabilityValues } from '../../api/limits';
import { DemoNotice } from '../../components/DemoNotice';
import { Flash } from '../../components/Flash';
import { EmptyState, ErrorState, LoadingState } from '../../components/QueryState';
import { SkillAutocomplete, type SelectedSkill } from '../../components/SkillAutocomplete';
import { isDemoMode } from '../../config';
import { useDebouncedValue } from '../../hooks/useDebouncedValue';

const maxSkillsShown = 5;

export function EmployeeListPage() {
  const [search, setSearch] = useState('');
  const [availability, setAvailability] = useState('');
  const [skill, setSkill] = useState<SelectedSkill | null>(null);
  const [page, setPage] = useState(0);
  const [pageSize, setPageSize] = useState(25);
  const q = useDebouncedValue(search.trim(), 300);
  const query = useEmployees({ q, availability, skillId: skill?.id, page: page + 1, pageSize });

  return (
    <Stack spacing={3}>
      <Flash />
      <Stack direction="row" sx={{ justifyContent: 'space-between', alignItems: 'center' }}>
        <Typography variant="h4" component="h1">
          Employees
        </Typography>
        {!isDemoMode() && (
          <Button variant="contained" component={RouterLink} to="/employees/new">
            Add employee
          </Button>
        )}
      </Stack>
      <DemoNotice />
      <Typography color="text.secondary">Fictional synthetic profiles. Archived employees are hidden.</Typography>

      <Paper variant="outlined" sx={{ p: 2 }}>
        <Stack direction={{ xs: 'column', md: 'row' }} spacing={2} sx={{ alignItems: { md: 'flex-start' } }}>
          <TextField
            label="Search name, title or skill"
            value={search}
            onChange={(e) => {
              setSearch(e.target.value);
              setPage(0);
            }}
            sx={{ flex: 2 }}
          />
          <TextField
            select
            label="Availability"
            value={availability}
            onChange={(e) => {
              setAvailability(e.target.value);
              setPage(0);
            }}
            sx={{ minWidth: 180 }}
          >
            <MenuItem value="">Any</MenuItem>
            {availabilityValues.map((a) => (
              <MenuItem key={a} value={a}>
                {a}
              </MenuItem>
            ))}
          </TextField>
          <Box sx={{ flex: 2 }}>
            {skill ? (
              <Chip label={`Skill: ${skill.name}`} onDelete={() => setSkill(null)} sx={{ mt: 1.5 }} />
            ) : (
              <SkillAutocomplete
                label="Filter by skill"
                excludeIds={[]}
                allowCreate={false}
                onSelect={(s) => {
                  setSkill(s);
                  setPage(0);
                }}
              />
            )}
          </Box>
        </Stack>
      </Paper>

      {query.isPending ? (
        <LoadingState label="Loading employees…" />
      ) : query.isError ? (
        <ErrorState title="Could not load employees." error={query.error} onRetry={() => void query.refetch()} />
      ) : query.data.total === 0 ? (
        <EmptyState>
          {q || availability || skill ? 'No employees match these filters.' : 'No employees yet. Seed the synthetic dataset or add one.'}
        </EmptyState>
      ) : (
        <Paper variant="outlined">
          <TableContainer>
            <Table aria-label="Employees">
              <TableHead>
                <TableRow>
                  <TableCell>Name</TableCell>
                  <TableCell>Title</TableCell>
                  <TableCell>Skills</TableCell>
                  <TableCell>Experience</TableCell>
                  <TableCell>Availability</TableCell>
                </TableRow>
              </TableHead>
              <TableBody>
                {query.data.items.map((e) => (
                  <TableRow key={e.id} hover>
                    <TableCell>
                      <Link component={RouterLink} to={`/employees/${e.id}`}>
                        {e.displayName}
                      </Link>
                    </TableCell>
                    <TableCell>
                      {e.title}
                      {e.department && (
                        <Typography variant="body2" color="text.secondary">
                          {e.department}
                        </Typography>
                      )}
                    </TableCell>
                    <TableCell>
                      {e.skills.slice(0, maxSkillsShown).join(', ')}
                      {e.skills.length > maxSkillsShown && ` +${e.skills.length - maxSkillsShown} more`}
                    </TableCell>
                    <TableCell>{e.totalYears === null ? 'Not stated' : `${e.totalYears} yrs`}</TableCell>
                    <TableCell>{e.availability}</TableCell>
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
