import Alert from '@mui/material/Alert';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import Chip from '@mui/material/Chip';
import FormControl from '@mui/material/FormControl';
import FormControlLabel from '@mui/material/FormControlLabel';
import FormLabel from '@mui/material/FormLabel';
import Paper from '@mui/material/Paper';
import Radio from '@mui/material/Radio';
import RadioGroup from '@mui/material/RadioGroup';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { useState } from 'react';
import type { ExtractionType, Suggestion } from '../../api/extraction';
import type { SkillKind } from '../../api/limits';
import { SkillAutocomplete, type SelectedSkill } from '../SkillAutocomplete';
import { mentionsAny } from './evidence';

export interface SkillChoice {
  id: string;
  name: string;
  aliases: string[];
}

interface Props {
  suggestion: Suggestion;
  type: ExtractionType;
  stale: boolean;
  accepted: boolean;
  override: SkillChoice | undefined;
  kindChoice: SkillKind | undefined;
  /** Kind of an existing form row for this skill ('present' for employees), or undefined if absent. */
  existingKindOf: (skillId: string) => SkillKind | 'present' | undefined;
  onAccept: (skill: SkillChoice) => void;
  onReject: () => void;
  onOverride: (skill: SkillChoice | undefined) => void;
  onKind: (kind: SkillKind) => void;
  onCreateRequest: (name: string) => void;
}

const kindHint: Record<string, string> = {
  required: 'The text says this skill is required.',
  preferred: 'The text says this skill is preferred.',
  unspecified: 'The text does not say whether this skill is required or preferred.',
};

/** The skill the suggestion would be accepted as: the person's choice, else the exact catalog match. */
export function targetOf(s: Suggestion, override: SkillChoice | undefined): SkillChoice | undefined {
  if (override) return override;
  return s.canonicalSkillId && s.canonicalName ? { id: s.canonicalSkillId, name: s.canonicalName, aliases: s.canonicalAliases } : undefined;
}

/**
 * Whether the verified evidence names the target skill. For a person's own choice only that skill's name and
 * aliases count (not the model's wording), so an edited choice never keeps evidence that does not support it.
 */
export function evidenceSupports(s: Suggestion, target: SkillChoice, overridden: boolean): boolean {
  return mentionsAny(s.evidence, overridden ? [target.name, ...target.aliases] : [s.name, target.name, ...target.aliases]);
}

/** One suggestion with its evidence and individual accept / edit / reject actions. Model text is rendered as plain text. */
export function SuggestionCard(props: Props) {
  const { suggestion: s, type, stale, accepted, override, kindChoice, existingKindOf } = props;
  const [choosing, setChoosing] = useState(false);
  const target = targetOf(s, override);
  const supported = target ? evidenceSupports(s, target, override !== undefined) : false;
  const existing = target ? existingKindOf(target.id) : undefined;
  const canAccept = !stale && !accepted && target !== undefined && supported && existing === undefined && (type === 'employee' || kindChoice !== undefined);

  const matchChip =
    override !== undefined ? (
      <Chip size="small" color="info" label={`Your choice: ${override.name}`} />
    ) : s.match === 'exact' ? (
      <Chip size="small" color="success" label={`Catalog: ${s.canonicalName}`} />
    ) : s.match === 'alias' ? (
      <Chip size="small" color="success" label={`Catalog: ${s.canonicalName} (alias “${s.name}”)`} />
    ) : (
      <Chip size="small" color="warning" label="Not in catalog" />
    );

  return (
    <Paper variant="outlined" sx={{ p: 2, opacity: stale ? 0.6 : 1 }} component="li" aria-label={`Suggestion ${s.name}`}>
      <Stack spacing={1.5}>
        <Stack direction="row" spacing={1} sx={{ alignItems: 'center', flexWrap: 'wrap', rowGap: 1 }}>
          <Typography sx={{ fontWeight: 600 }}>{s.name}</Typography>
          {matchChip}
          {accepted && <Chip size="small" color="primary" label="Added to form — not saved yet" />}
        </Stack>
        <Box component="blockquote" sx={{ m: 0, pl: 1.5, borderLeft: 3, borderColor: 'divider' }}>
          <Typography variant="body2" color="text.secondary">
            Evidence: “{s.evidence}”
          </Typography>
        </Box>

        {type === 'project' && (
          <FormControl disabled={stale || accepted}>
            <FormLabel id={`${s.id}-kind`}>
              {s.kind === 'required' || s.kind === 'preferred'
                ? `Add as — preselected from the text; change it if needed. Accept confirms your choice. ${kindHint[s.kind]}`
                : `Add as — choose Required or Preferred before accepting. ${kindHint.unspecified}`}
            </FormLabel>
            <RadioGroup row aria-labelledby={`${s.id}-kind`} value={kindChoice ?? ''} onChange={(e) => props.onKind(e.target.value as SkillKind)}>
              <FormControlLabel value="Required" control={<Radio />} label="Required" />
              <FormControlLabel value="Preferred" control={<Radio />} label="Preferred" />
            </RadioGroup>
          </FormControl>
        )}

        {!accepted && target === undefined && (
          <Alert severity="warning" variant="outlined">
            “{s.name}” is not in the skill catalog. Choose an existing skill, or explicitly create a catalog skill.
          </Alert>
        )}
        {!accepted && target !== undefined && !supported && (
          <Alert severity="warning" variant="outlined">
            The evidence does not name {target.name}, so it cannot be added as AI-confirmed with this evidence. Add {target.name} manually with
            the skill search instead, or choose another skill.
          </Alert>
        )}
        {!accepted && target !== undefined && existing !== undefined && (
          <Alert severity="info" variant="outlined">
            {target.name} is already in this form{existing === 'present' ? '' : ` as ${existing}`}. The existing entry is kept unchanged.
          </Alert>
        )}

        {!accepted && !stale && s.match === 'unknown' && override === undefined && s.possibleMatches.length > 0 && (
          <Stack direction="row" spacing={1} sx={{ alignItems: 'center', flexWrap: 'wrap', rowGap: 1 }}>
            <Typography variant="body2" color="text.secondary">
              Possible catalog matches (not equivalent):
            </Typography>
            {s.possibleMatches.map((p) => (
              <Chip key={p.id} size="small" variant="outlined" label={`Use ${p.canonicalName}`} onClick={() => props.onOverride({ id: p.id, name: p.canonicalName, aliases: p.aliases })} />
            ))}
          </Stack>
        )}

        {!accepted && !stale && choosing && (
          <SkillAutocomplete
            label="Choose a catalog skill"
            excludeIds={[]}
            allowCreate={false}
            onSelect={(skill: SelectedSkill) => {
              props.onOverride({ id: skill.id, name: skill.name, aliases: skill.aliases ?? [] });
              setChoosing(false);
            }}
          />
        )}

        {!accepted && (
          <Stack direction="row" spacing={1} sx={{ flexWrap: 'wrap', rowGap: 1 }}>
            <Button variant="contained" size="small" disabled={!canAccept} onClick={() => target && props.onAccept(target)}>
              Accept
            </Button>
            <Button size="small" disabled={stale} onClick={() => setChoosing((c) => !c)}>
              {choosing ? 'Close skill search' : 'Choose another skill'}
            </Button>
            {override !== undefined && (
              <Button size="small" disabled={stale} onClick={() => props.onOverride(undefined)}>
                Undo choice
              </Button>
            )}
            {s.match === 'unknown' && override === undefined && (
              <Button size="small" disabled={stale} onClick={() => props.onCreateRequest(s.name)}>
                Create catalog skill “{s.name}”…
              </Button>
            )}
            <Button size="small" color="error" onClick={props.onReject}>
              Reject
            </Button>
          </Stack>
        )}
      </Stack>
    </Paper>
  );
}
