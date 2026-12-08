import Button from '@mui/material/Button';
import MenuItem from '@mui/material/MenuItem';
import Paper from '@mui/material/Paper';
import Stack from '@mui/material/Stack';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import { limits } from '../api/limits';
import { SkillAutocomplete } from './SkillAutocomplete';

export interface EmployeeSkillRow {
  skillId: string;
  skillName: string;
  proficiency: string;
  years: string;
  evidence: string;
  source: string;
}

interface Props {
  rows: EmployeeSkillRow[];
  onChange: (rows: EmployeeSkillRow[]) => void;
  errors: Record<string, string[]>;
}

const proficiencyLabels: Record<string, string> = { '1': '1 — basic', '2': '2 — working', '3': '3 — strong', '4': '4 — expert' };

/** Confirmed structured skills. Proficiency and years are optional and never inferred. */
export function EmployeeSkillsEditor({ rows, onChange, errors }: Props) {
  const update = (index: number, patch: Partial<EmployeeSkillRow>) =>
    onChange(rows.map((row, i) => (i === index ? { ...row, ...patch } : row)));

  return (
    <Stack spacing={2}>
      <SkillAutocomplete
        label="Add skill"
        excludeIds={rows.map((r) => r.skillId)}
        onSelect={(skill) => {
          if (!rows.some((r) => r.skillId === skill.id)) {
            onChange([...rows, { skillId: skill.id, skillName: skill.name, proficiency: '', years: '', evidence: '', source: 'manual' }]);
          }
        }}
      />
      {errors['skills'] && <Typography color="error">{errors['skills'].join(' ')}</Typography>}
      {rows.length === 0 && <Typography color="text.secondary">No skills yet.</Typography>}
      {rows.map((row, i) => {
        const err = (field: string) => errors[`skills[${i}].${field}`]?.join(' ');
        return (
          <Paper key={row.skillId} variant="outlined" sx={{ p: 2 }}>
            <Stack direction={{ xs: 'column', md: 'row' }} spacing={2} sx={{ alignItems: { md: 'flex-start' } }}>
              <Typography sx={{ minWidth: 180, pt: { md: 2 }, fontWeight: 600 }}>{row.skillName}</Typography>
              <TextField
                select
                label="Proficiency (optional)"
                value={row.proficiency}
                onChange={(e) => update(i, { proficiency: e.target.value })}
                error={Boolean(err('proficiency'))}
                helperText={err('proficiency')}
                sx={{ minWidth: 190 }}
              >
                <MenuItem value="">Not stated</MenuItem>
                {Object.entries(proficiencyLabels).map(([v, l]) => (
                  <MenuItem key={v} value={v}>
                    {l}
                  </MenuItem>
                ))}
              </TextField>
              <TextField
                label="Years (optional)"
                type="number"
                value={row.years}
                onChange={(e) => update(i, { years: e.target.value })}
                error={Boolean(err('years'))}
                helperText={err('years') ?? `0–${limits.maxYears}`}
                slotProps={{ htmlInput: { min: 0, max: limits.maxYears, step: 0.5 } }}
                sx={{ width: 150 }}
              />
              <TextField
                label="Evidence (optional)"
                value={row.evidence}
                onChange={(e) => update(i, { evidence: e.target.value })}
                error={Boolean(err('evidence')) || row.evidence.length > limits.evidence}
                helperText={err('evidence') ?? `${row.evidence.length} / ${limits.evidence}`}
                sx={{ flex: 1 }}
              />
              <Button
                color="error"
                onClick={() => onChange(rows.filter((_, j) => j !== i))}
                aria-label={`Remove ${row.skillName}`}
                sx={{ mt: { md: 1 } }}
              >
                Remove
              </Button>
            </Stack>
            {err('skillId') && <Typography color="error">{err('skillId')}</Typography>}
          </Paper>
        );
      })}
    </Stack>
  );
}
