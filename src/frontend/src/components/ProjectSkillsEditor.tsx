import Box from '@mui/material/Box';
import Chip from '@mui/material/Chip';
import Paper from '@mui/material/Paper';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import type { SkillKind } from '../api/limits';
import { SkillAutocomplete } from './SkillAutocomplete';

export interface ProjectSkillRow {
  skillId: string;
  skillName: string;
  kind: SkillKind;
}

interface Props {
  rows: ProjectSkillRow[];
  onChange: (rows: ProjectSkillRow[]) => void;
  errors: Record<string, string[]>;
}

const otherKind = (kind: SkillKind): SkillKind => (kind === 'Required' ? 'Preferred' : 'Required');

/**
 * Required and preferred skill lists. A skill can be in only one list (one row per skill): it is disabled in
 * the other list's search and must be moved explicitly.
 */
export function ProjectSkillsEditor({ rows, onChange, errors }: Props) {
  const section = (kind: SkillKind, description: string) => {
    const items = rows.filter((r) => r.kind === kind);
    return (
      <Paper variant="outlined" sx={{ p: 2, flex: 1 }} component="section" aria-label={`${kind} skills`}>
        <Typography variant="h6" component="h3">
          {kind} skills
        </Typography>
        <Typography variant="body2" color="text.secondary" sx={{ mb: 2 }}>
          {description}
        </Typography>
        <SkillAutocomplete
          label={`Add ${kind.toLowerCase()} skill`}
          excludeIds={items.map((r) => r.skillId)}
          disabledReason={(id) => (rows.some((r) => r.skillId === id && r.kind !== kind) ? `already ${otherKind(kind).toLowerCase()}` : undefined)}
          onSelect={(skill) => {
            if (!rows.some((r) => r.skillId === skill.id)) {
              onChange([...rows, { skillId: skill.id, skillName: skill.name, kind }]);
            }
          }}
        />
        <Box sx={{ display: 'flex', flexWrap: 'wrap', gap: 1, mt: 2 }}>
          {items.length === 0 && <Typography color="text.secondary">None.</Typography>}
          {items.map((row) => {
            const index = rows.indexOf(row);
            const error = errors[`skills[${index}].skillId`] ?? errors[`skills[${index}].kind`];
            return (
              <Stack key={row.skillId} direction="row" spacing={0.5} sx={{ alignItems: 'center' }}>
                <Chip
                  label={row.skillName}
                  color={error ? 'error' : kind === 'Required' ? 'primary' : 'default'}
                  onDelete={() => onChange(rows.filter((r) => r.skillId !== row.skillId))}
                />
                <Chip
                  variant="outlined"
                  size="small"
                  label={`Move to ${otherKind(kind).toLowerCase()}`}
                  onClick={() => onChange(rows.map((r) => (r.skillId === row.skillId ? { ...r, kind: otherKind(kind) } : r)))}
                />
                {error && <Typography color="error">{error.join(' ')}</Typography>}
              </Stack>
            );
          })}
        </Box>
      </Paper>
    );
  };

  return (
    <Stack spacing={2}>
      <Stack direction={{ xs: 'column', md: 'row' }} spacing={2}>
        {section('Required', 'Hard requirement: only employees with every required skill confirmed are eligible.')}
        {section('Preferred', 'Nice to have; never required for eligibility.')}
      </Stack>
      {errors['skills'] && <Typography color="error">{errors['skills'].join(' ')}</Typography>}
    </Stack>
  );
}
