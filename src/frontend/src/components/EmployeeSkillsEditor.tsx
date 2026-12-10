import Alert from '@mui/material/Alert';
import Button from '@mui/material/Button';
import Chip from '@mui/material/Chip';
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
  /** Accepted from an AI suggestion in this session and not saved yet (UI-only; never sent to the API). */
  aiPending?: boolean;
}

interface Props {
  rows: EmployeeSkillRow[];
  onChange: (rows: EmployeeSkillRow[]) => void;
  errors: Record<string, string[]>;
  /** Skill IDs of AI-confirmed rows (saved or not) whose evidence is no longer in the experience text. */
  staleIds?: ReadonlySet<string>;
}

const proficiencyLabels: Record<string, string> = { '1': '1 — basic', '2': '2 — working', '3': '3 — strong', '4': '4 — expert' };

/** Confirmed structured skills. Proficiency and years are optional and never inferred. */
export function EmployeeSkillsEditor({ rows, onChange, errors, staleIds }: Props) {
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
        const aiConfirmed = row.source === 'ai_confirmed';
        const stale = staleIds?.has(row.skillId) === true;
        return (
          <Paper key={row.skillId} variant="outlined" sx={{ p: 2, borderColor: stale ? 'warning.main' : undefined }}>
            {aiConfirmed && (
              <Stack direction="row" spacing={1} sx={{ mb: 1, alignItems: 'center', flexWrap: 'wrap', rowGap: 1 }}>
                <Chip size="small" color="primary" variant="outlined" label={row.aiPending ? 'AI-confirmed · not saved yet' : 'AI-confirmed'} />
                {stale ? (
                  <Button size="small" onClick={() => update(i, { source: 'manual', aiPending: false, evidence: '' })}>
                    Convert to manual (clears evidence)
                  </Button>
                ) : (
                  <Button size="small" onClick={() => update(i, { source: 'manual', aiPending: false })}>
                    Make manual (edit evidence)
                  </Button>
                )}
              </Stack>
            )}
            {stale && (
              <Alert severity="warning" sx={{ mb: 1 }}>
                The evidence for {row.skillName} is no longer in the Experience text, so it cannot stay AI-confirmed. Remove it, re-run extraction for
                valid evidence, convert it to manual (clears the evidence), or restore the text.
              </Alert>
            )}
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
                label={aiConfirmed ? 'Evidence (verified excerpt, read-only)' : 'Evidence (optional)'}
                value={row.evidence}
                onChange={(e) => update(i, { evidence: e.target.value })}
                error={Boolean(err('evidence')) || row.evidence.length > limits.evidence}
                helperText={err('evidence') ?? `${row.evidence.length} / ${limits.evidence}`}
                slotProps={{ htmlInput: { readOnly: aiConfirmed } }}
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
