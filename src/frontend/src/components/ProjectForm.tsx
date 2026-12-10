import Alert from '@mui/material/Alert';
import Button from '@mui/material/Button';
import Checkbox from '@mui/material/Checkbox';
import FormControlLabel from '@mui/material/FormControlLabel';
import FormHelperText from '@mui/material/FormHelperText';
import MenuItem from '@mui/material/MenuItem';
import Paper from '@mui/material/Paper';
import Stack from '@mui/material/Stack';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import { useState, type FormEvent } from 'react';
import { errorMessage } from '../api/client';
import { limits, projectStatusValues, type ProjectStatus } from '../api/limits';
import type { Project, ProjectInput } from '../api/projects';
import { isEvidenceInSource } from './extraction/evidence';
import { SkillExtractionPanel } from './extraction/SkillExtractionPanel';
import { fieldErrorsOf, first, optionalNumber } from './formUtils';
import { ProjectSkillsEditor, type ProjectSkillRow } from './ProjectSkillsEditor';
import { TextFieldWithCounter } from './TextFieldWithCounter';

export interface ProjectFormValues {
  name: string;
  description: string;
  minimumYears: string;
  availabilityRequired: boolean;
  status: ProjectStatus;
  startDate: string;
  endDate: string;
  skills: ProjectSkillRow[];
}

export const emptyProject: ProjectFormValues = {
  name: '',
  description: '',
  minimumYears: '',
  availabilityRequired: false,
  status: 'Draft',
  startDate: '',
  endDate: '',
  skills: [],
};

export function projectToValues(p: Project): ProjectFormValues {
  return {
    name: p.name,
    description: p.description,
    minimumYears: p.minimumYears === null ? '' : String(p.minimumYears),
    availabilityRequired: p.availabilityRequired,
    status: p.status,
    startDate: p.startDate ?? '',
    endDate: p.endDate ?? '',
    skills: p.skills.map((s) => ({ skillId: s.skillId, skillName: s.skillName, kind: s.kind })),
  };
}

export function valuesToProjectInput(v: ProjectFormValues): ProjectInput {
  return {
    name: v.name,
    description: v.description,
    minimumYears: optionalNumber(v.minimumYears),
    availabilityRequired: v.availabilityRequired,
    status: v.status,
    startDate: v.startDate === '' ? null : v.startDate,
    endDate: v.endDate === '' ? null : v.endDate,
    skills: v.skills.map((s) => ({ skillId: s.skillId, kind: s.kind, notes: null })),
  };
}

interface Props {
  initial: ProjectFormValues;
  submitLabel: string;
  saving: boolean;
  error: unknown;
  onSubmit: (input: ProjectInput) => void;
  onCancel: () => void;
  /** Existing project ID (edit mode), sent with extraction requests for the held-out guard. */
  projectId?: string;
  /** Held-out test project: AI extraction is disabled. */
  extractionLocked?: boolean;
}

export function ProjectForm({ initial, submitLabel, saving, error, onSubmit, onCancel, projectId, extractionLocked = false }: Props) {
  const [values, setValues] = useState(initial);
  const errors = fieldErrorsOf(error);
  const set = <K extends keyof ProjectFormValues>(key: K, value: ProjectFormValues[K]) => setValues((v) => ({ ...v, [key]: value }));
  const datesInvalid = values.startDate !== '' && values.endDate !== '' && values.endDate < values.startDate;
  const overLimit = values.name.length > limits.projectName || values.description.length > limits.projectDescription;
  const noRequired = !values.skills.some((s) => s.kind === 'Required');

  // Unsaved AI-accepted rows whose evidence no longer appears in the description need reconfirmation or removal.
  const staleIds = new Set(values.skills.filter((s) => s.aiEvidence !== undefined && !isEvidenceInSource(s.aiEvidence, values.description)).map((s) => s.skillId));

  const submit = (event: FormEvent) => {
    event.preventDefault();
    if (staleIds.size > 0) {
      return;
    }
    onSubmit(valuesToProjectInput(values));
  };

  return (
    <form onSubmit={submit} noValidate aria-label="Project form">
      <Stack spacing={3}>
        {error !== null && error !== undefined && (
          <Alert severity="error">
            {Object.keys(errors).length > 0 ? 'Please correct the highlighted fields.' : `Save failed: ${errorMessage(error)}`}
          </Alert>
        )}
        <Paper variant="outlined" sx={{ p: 3 }}>
          <Stack spacing={2}>
            <TextFieldWithCounter label="Project name" required value={values.name} onChange={(v) => set('name', v)} maxLength={limits.projectName} serverError={first(errors, 'name')} />
            <TextFieldWithCounter label="Description" required multiline minRows={5} value={values.description} onChange={(v) => set('description', v)} maxLength={limits.projectDescription} serverError={first(errors, 'description')} />
            <Stack direction={{ xs: 'column', md: 'row' }} spacing={2}>
              <TextField select label="Status" value={values.status} onChange={(e) => set('status', e.target.value as ProjectStatus)} error={Boolean(first(errors, 'status'))} helperText={first(errors, 'status')} fullWidth>
                {projectStatusValues.map((s) => (
                  <MenuItem key={s} value={s}>
                    {s}
                  </MenuItem>
                ))}
              </TextField>
              <TextField
                label="Start date (optional)"
                type="date"
                value={values.startDate}
                onChange={(e) => set('startDate', e.target.value)}
                error={Boolean(first(errors, 'startDate'))}
                helperText={first(errors, 'startDate')}
                slotProps={{ inputLabel: { shrink: true } }}
                fullWidth
              />
              <TextField
                label="End date (optional)"
                type="date"
                value={values.endDate}
                onChange={(e) => set('endDate', e.target.value)}
                error={datesInvalid || Boolean(first(errors, 'endDate'))}
                helperText={first(errors, 'endDate') ?? (datesInvalid ? 'End date must be on or after the start date.' : undefined)}
                slotProps={{ inputLabel: { shrink: true } }}
                fullWidth
              />
            </Stack>
          </Stack>
        </Paper>

        <Paper variant="outlined" sx={{ p: 3 }}>
          <Typography variant="h6" component="h2" gutterBottom>
            Eligibility requirements
          </Typography>
          <Stack direction={{ xs: 'column', md: 'row' }} spacing={3} sx={{ alignItems: { md: 'flex-start' } }}>
            <TextField
              label="Minimum total years (optional)"
              type="number"
              value={values.minimumYears}
              onChange={(e) => set('minimumYears', e.target.value)}
              error={Boolean(first(errors, 'minimumYears'))}
              helperText={first(errors, 'minimumYears') ?? 'Empty or 0 = no minimum. When set, unknown experience is not eligible.'}
              slotProps={{ htmlInput: { min: 0, max: limits.maxMinimumYears, step: 0.5 } }}
              sx={{ maxWidth: 360 }}
            />
            <div>
              <FormControlLabel
                control={<Checkbox checked={values.availabilityRequired} onChange={(e) => set('availabilityRequired', e.target.checked)} />}
                label="Availability required"
              />
              <FormHelperText>When checked, only employees marked Available are eligible.</FormHelperText>
            </div>
          </Stack>
        </Paper>

        <SkillExtractionPanel
          type="project"
          sourceText={values.description}
          sourceLabel="Description"
          maxLength={limits.projectDescription}
          projectId={projectId}
          locked={extractionLocked}
          existing={values.skills.map((s) => ({ skillId: s.skillId, kind: s.kind }))}
          onAccept={(a) =>
            setValues((v) =>
              a.kind === undefined || v.skills.some((s) => s.skillId === a.skillId)
                ? v // one row per skill: an existing Required/Preferred entry is never replaced
                : { ...v, skills: [...v.skills, { skillId: a.skillId, skillName: a.skillName, kind: a.kind, aiEvidence: a.evidence }] },
            )
          }
        />

        <Paper variant="outlined" sx={{ p: 3 }}>
          <Typography variant="h6" component="h2" gutterBottom>
            Skills
          </Typography>
          {noRequired && (
            <Alert severity="info" sx={{ mb: 2 }}>
              No required skills: this is valid, but every active employee will pass the skill gate.
            </Alert>
          )}
          <ProjectSkillsEditor rows={values.skills} onChange={(rows) => set('skills', rows)} errors={errors} staleIds={staleIds} />
        </Paper>

        {staleIds.size > 0 && (
          <Alert severity="warning">
            {staleIds.size} AI-suggested skill{staleIds.size === 1 ? ' has' : 's have'} evidence that is no longer in the description. Before saving,
            remove {staleIds.size === 1 ? 'it' : 'them'}, re-run extraction, or keep {staleIds.size === 1 ? 'it' : 'them'} as a manual requirement (the AI
            evidence is dropped; project skills store no AI provenance).
          </Alert>
        )}
        <Stack direction="row" spacing={2}>
          <Button type="submit" variant="contained" disabled={saving || overLimit || datesInvalid || staleIds.size > 0}>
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
