import Alert from '@mui/material/Alert';
import Button from '@mui/material/Button';
import MenuItem from '@mui/material/MenuItem';
import Paper from '@mui/material/Paper';
import Stack from '@mui/material/Stack';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import { useState, type FormEvent } from 'react';
import { errorMessage } from '../api/client';
import type { Employee, EmployeeInput } from '../api/employees';
import { availabilityValues, limits, type Availability } from '../api/limits';
import { CertificationRowsEditor, type CertificationRow } from './CertificationRowsEditor';
import { isEvidenceInSource } from './extraction/evidence';
import { SkillExtractionPanel } from './extraction/SkillExtractionPanel';
import { EmployeeSkillsEditor, type EmployeeSkillRow } from './EmployeeSkillsEditor';
import { fieldErrorsOf, first, optionalNumber } from './formUtils';
import { TextFieldWithCounter } from './TextFieldWithCounter';

export interface EmployeeFormValues {
  displayName: string;
  title: string;
  department: string;
  summary: string;
  experienceText: string;
  totalYears: string;
  availability: Availability;
  skills: EmployeeSkillRow[];
  certifications: CertificationRow[];
}

export const emptyEmployee: EmployeeFormValues = {
  displayName: '',
  title: '',
  department: '',
  summary: '',
  experienceText: '',
  totalYears: '',
  availability: 'Unknown',
  skills: [],
  certifications: [],
};

export function employeeToValues(e: Employee): EmployeeFormValues {
  return {
    displayName: e.displayName,
    title: e.title,
    department: e.department ?? '',
    summary: e.summary,
    experienceText: e.experienceText,
    totalYears: e.totalYears === null ? '' : String(e.totalYears),
    availability: e.availability,
    skills: e.skills.map((s) => ({
      skillId: s.skillId,
      skillName: s.skillName,
      proficiency: s.proficiency === null ? '' : String(s.proficiency),
      years: s.years === null ? '' : String(s.years),
      evidence: s.evidence ?? '',
      source: s.source,
    })),
    certifications: e.certifications.map((c) => ({ name: c.name, issuer: c.issuer ?? '', year: c.year === null ? '' : String(c.year) })),
  };
}

export function valuesToInput(v: EmployeeFormValues): EmployeeInput {
  return {
    displayName: v.displayName,
    title: v.title,
    department: v.department.trim() === '' ? null : v.department,
    summary: v.summary,
    experienceText: v.experienceText,
    totalYears: optionalNumber(v.totalYears),
    availability: v.availability,
    skills: v.skills.map((s) => ({
      skillId: s.skillId,
      proficiency: optionalNumber(s.proficiency),
      years: optionalNumber(s.years),
      evidence: s.evidence.trim() === '' ? null : s.evidence,
      source: s.source,
    })),
    certifications: v.certifications.map((c) => ({ name: c.name, issuer: c.issuer.trim() === '' ? null : c.issuer, year: optionalNumber(c.year) })),
  };
}

interface Props {
  initial: EmployeeFormValues;
  submitLabel: string;
  saving: boolean;
  error: unknown;
  onSubmit: (input: EmployeeInput) => void;
  onCancel: () => void;
}

/** Shared create/edit form. All validation is repeated on the server; nothing is truncated. */
export function EmployeeForm({ initial, submitLabel, saving, error, onSubmit, onCancel }: Props) {
  const [values, setValues] = useState(initial);
  const errors = fieldErrorsOf(error);
  const set = <K extends keyof EmployeeFormValues>(key: K, value: EmployeeFormValues[K]) => setValues((v) => ({ ...v, [key]: value }));
  const overLimit =
    values.summary.length > limits.summary ||
    values.experienceText.length > limits.experienceText ||
    values.displayName.length > limits.displayName ||
    values.title.length > limits.title;

  // AI-confirmed rows (saved or not) whose evidence is no longer in the current experience text cannot be saved as
  // AI-confirmed (D83; the server enforces the same rule and also checks that the evidence names the skill).
  const staleIds = new Set(values.skills.filter((s) => s.source === 'ai_confirmed' && !isEvidenceInSource(s.evidence, values.experienceText)).map((s) => s.skillId));

  const submit = (event: FormEvent) => {
    event.preventDefault();
    if (staleIds.size > 0) {
      return;
    }
    onSubmit(valuesToInput(values));
  };

  return (
    <form onSubmit={submit} noValidate aria-label="Employee form">
      <Stack spacing={3}>
        {error !== null && error !== undefined && (
          <Alert severity="error">
            {Object.keys(errors).length > 0 ? 'Please correct the highlighted fields.' : `Save failed: ${errorMessage(error)}`}
          </Alert>
        )}
        <Paper variant="outlined" sx={{ p: 3 }}>
          <Stack spacing={2}>
            <Typography variant="h6" component="h2">
              Profile
            </Typography>
            <Stack direction={{ xs: 'column', md: 'row' }} spacing={2}>
              <TextFieldWithCounter label="Display name (fictional)" required value={values.displayName} onChange={(v) => set('displayName', v)} maxLength={limits.displayName} serverError={first(errors, 'displayName')} />
              <TextFieldWithCounter label="Title" required value={values.title} onChange={(v) => set('title', v)} maxLength={limits.title} serverError={first(errors, 'title')} />
            </Stack>
            <Stack direction={{ xs: 'column', md: 'row' }} spacing={2}>
              <TextFieldWithCounter label="Department (optional)" value={values.department} onChange={(v) => set('department', v)} maxLength={limits.department} serverError={first(errors, 'department')} />
              <TextField
                label="Total years of experience (optional)"
                type="number"
                value={values.totalYears}
                onChange={(e) => set('totalYears', e.target.value)}
                error={Boolean(first(errors, 'totalYears'))}
                helperText={first(errors, 'totalYears') ?? 'Leave empty if unknown. 0–60, one decimal.'}
                slotProps={{ htmlInput: { min: 0, max: limits.maxYears, step: 0.5 } }}
                fullWidth
              />
              <TextField
                select
                label="Availability"
                value={values.availability}
                onChange={(e) => set('availability', e.target.value as Availability)}
                error={Boolean(first(errors, 'availability'))}
                helperText={first(errors, 'availability')}
                fullWidth
              >
                {availabilityValues.map((a) => (
                  <MenuItem key={a} value={a}>
                    {a}
                  </MenuItem>
                ))}
              </TextField>
            </Stack>
            <TextFieldWithCounter label="Summary" multiline minRows={2} value={values.summary} onChange={(v) => set('summary', v)} maxLength={limits.summary} serverError={first(errors, 'summary')} />
            <TextFieldWithCounter label="Experience (free text)" multiline minRows={5} value={values.experienceText} onChange={(v) => set('experienceText', v)} maxLength={limits.experienceText} serverError={first(errors, 'experienceText')} />
          </Stack>
        </Paper>

        <SkillExtractionPanel
          type="employee"
          sourceText={values.experienceText}
          sourceLabel="Experience (free text)"
          maxLength={limits.experienceText}
          // A stale AI-confirmed row can receive fresh evidence from a new extraction; any other existing row is kept as is.
          existing={values.skills.filter((s) => !staleIds.has(s.skillId)).map((s) => ({ skillId: s.skillId }))}
          onAccept={(a) =>
            setValues((v) => {
              const current = v.skills.find((s) => s.skillId === a.skillId);
              if (current === undefined) {
                return { ...v, skills: [...v.skills, { skillId: a.skillId, skillName: a.skillName, proficiency: '', years: '', evidence: a.evidence, source: 'ai_confirmed', aiPending: true }] };
              }
              const refreshable = current.source === 'ai_confirmed' && !isEvidenceInSource(current.evidence, v.experienceText) && isEvidenceInSource(a.evidence, v.experienceText);
              return refreshable
                ? { ...v, skills: v.skills.map((s) => (s.skillId === a.skillId ? { ...s, evidence: a.evidence, aiPending: true } : s)) }
                : v; // an existing valid row is never replaced
            })
          }
        />

        <Paper variant="outlined" sx={{ p: 3 }}>
          <Typography variant="h6" component="h2" gutterBottom>
            Confirmed skills
          </Typography>
          <EmployeeSkillsEditor rows={values.skills} onChange={(rows) => set('skills', rows)} errors={errors} staleIds={staleIds} />
        </Paper>

        <Paper variant="outlined" sx={{ p: 3 }}>
          <Typography variant="h6" component="h2" gutterBottom>
            Certifications (synthetic)
          </Typography>
          <CertificationRowsEditor rows={values.certifications} onChange={(rows) => set('certifications', rows)} errors={errors} />
        </Paper>

        {staleIds.size > 0 && (
          <Alert severity="warning">
            {staleIds.size} AI-confirmed skill{staleIds.size === 1 ? ' has' : 's have'} evidence that is no longer in the Experience text. Before saving,
            remove {staleIds.size === 1 ? 'it' : 'them'}, re-run extraction to get valid evidence, or convert to manual (clears the evidence).
          </Alert>
        )}
        <Stack direction="row" spacing={2}>
          <Button type="submit" variant="contained" disabled={saving || overLimit || staleIds.size > 0}>
            {saving ? 'Saving…' : submitLabel}
          </Button>
          <Button onClick={onCancel} disabled={saving}>
            Cancel
          </Button>
        </Stack>
      </Stack>
    </form>
  );
}
