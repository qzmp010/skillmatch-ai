import Alert from '@mui/material/Alert';
import Button from '@mui/material/Button';
import CircularProgress from '@mui/material/CircularProgress';
import Dialog from '@mui/material/Dialog';
import DialogActions from '@mui/material/DialogActions';
import DialogContent from '@mui/material/DialogContent';
import DialogContentText from '@mui/material/DialogContentText';
import DialogTitle from '@mui/material/DialogTitle';
import Paper from '@mui/material/Paper';
import Stack from '@mui/material/Stack';
import Typography from '@mui/material/Typography';
import { useEffect, useRef, useState } from 'react';
import { ApiError, errorMessage, isAbortError } from '../../api/client';
import { extractSkills, useExtractionStatus, type ExtractionCost, type ExtractionResponse, type ExtractionType, type ExtractionUsage } from '../../api/extraction';
import type { SkillKind } from '../../api/limits';
import { createSkill, searchSkills } from '../../api/skills';
import { SuggestionCard, type SkillChoice } from './SuggestionCard';

export interface AcceptedSuggestion {
  skillId: string;
  skillName: string;
  /** Verified excerpt of the source text at the time of extraction. */
  evidence: string;
  /** Project only: the person's explicit choice. */
  kind?: SkillKind;
}

interface Props {
  type: ExtractionType;
  /** Current text of the source field (employee experience text or project description). */
  sourceText: string;
  sourceLabel: string;
  maxLength: number;
  /** Existing project ID, so the server can refuse held-out projects. */
  projectId?: string;
  /** Held-out test project: extraction is disabled. */
  locked?: boolean;
  /** Current form rows (for duplicate prevention and Required/Preferred exclusivity). */
  existing: { skillId: string; kind?: SkillKind }[];
  onAccept: (accepted: AcceptedSuggestion) => void;
}

type RunState =
  | { status: 'idle' }
  | { status: 'loading' }
  | { status: 'cancelled' }
  | { status: 'error'; error: unknown }
  | { status: 'done'; response: ExtractionResponse; submittedText: string };

/**
 * Project only (D84): preselect Required/Preferred from the server-validated kind. `unspecified` (or a missing kind)
 * stays unselected; nothing is inferred. A preselection is only a default: the person can change it, and only Accept
 * adds the suggestion to the form.
 */
export function preselectedKinds(response: ExtractionResponse): Record<string, SkillKind | undefined> {
  const kinds: Record<string, SkillKind | undefined> = {};
  for (const s of response.suggestions) {
    if (s.kind === 'required') kinds[s.id] = 'Required';
    else if (s.kind === 'preferred') kinds[s.id] = 'Preferred';
  }
  return kinds;
}

function formatCost(cost: ExtractionCost | undefined): string {
  if (!cost) return '';
  if (cost.status === 'estimated' && cost.estimatedUsd !== null) return `estimated cost ≈ $${cost.estimatedUsd.toFixed(6)} (estimate, not Anthropic billing)`;
  if (cost.status === 'unavailable') return 'cost estimate unavailable for this model or rate card';
  return 'cost unknown (no usage was reported; a charge may still have occurred)';
}

function formatUsage(usage: ExtractionUsage | null | undefined): string {
  return usage ? `${usage.inputTokens} input / ${usage.outputTokens} output tokens (output includes thinking)` : 'token usage not reported';
}

/**
 * Optional, suggestion-only AI skill extraction. It runs only when the person clicks "Extract skills"; never on
 * mount, typing or opening an entity. Each suggestion is accepted, edited or rejected individually and accepted
 * suggestions change only the form; nothing is saved until the form's normal Save. Responses for older text or
 * cancelled requests are discarded. Changing the source text marks pending suggestions stale.
 */
export function SkillExtractionPanel({ type, sourceText, sourceLabel, maxLength, projectId, locked = false, existing, onAccept }: Props) {
  const status = useExtractionStatus();
  const [run, setRun] = useState<RunState>({ status: 'idle' });
  const [accepted, setAccepted] = useState<Record<string, boolean>>({});
  const [rejected, setRejected] = useState<Record<string, boolean>>({});
  const [overrides, setOverrides] = useState<Record<string, SkillChoice | undefined>>({});
  const [kinds, setKinds] = useState<Record<string, SkillKind | undefined>>({});
  const [createName, setCreateName] = useState<string | null>(null);
  const [createFor, setCreateFor] = useState<string | null>(null);
  const [createError, setCreateError] = useState<string | null>(null);
  const [creating, setCreating] = useState(false);
  const sequence = useRef(0);
  const controller = useRef<AbortController | null>(null);

  useEffect(() => () => controller.current?.abort(), []);

  const configured = status.data?.configured === true;
  const blank = sourceText.trim() === '';
  const tooLong = sourceText.length > maxLength;
  const loading = run.status === 'loading';
  const stale = run.status === 'done' && run.submittedText !== sourceText;

  async function extract() {
    controller.current?.abort();
    const abort = new AbortController();
    controller.current = abort;
    const mine = ++sequence.current;
    const submittedText = sourceText;
    setRun({ status: 'loading' });
    setAccepted({});
    setRejected({});
    setOverrides({});
    setKinds({});
    try {
      const response = await extractSkills({ type, text: submittedText, ...(projectId ? { projectId } : {}) }, abort.signal);
      if (mine !== sequence.current || abort.signal.aborted) return; // superseded or cancelled: discard
      if (type === 'project') setKinds(preselectedKinds(response));
      setRun({ status: 'done', response, submittedText });
    } catch (error) {
      if (mine !== sequence.current || abort.signal.aborted || isAbortError(error)) return;
      setRun({ status: 'error', error });
    }
  }

  function cancel() {
    sequence.current++;
    controller.current?.abort();
    controller.current = null;
    setRun({ status: 'cancelled' });
  }

  function existingKindOf(skillId: string): SkillKind | 'present' | undefined {
    const row = existing.find((e) => e.skillId === skillId);
    return row ? (row.kind ?? 'present') : undefined;
  }

  async function confirmCreate() {
    if (!createName || !createFor) return;
    setCreating(true);
    setCreateError(null);
    try {
      let choice: SkillChoice;
      try {
        const created = await createSkill(createName);
        choice = { id: created.id, name: created.canonicalName, aliases: created.aliases };
      } catch (e) {
        if (e instanceof ApiError && e.status === 409 && e.existingSkillId) {
          const found = (await searchSkills(createName)).find((s) => s.id === e.existingSkillId);
          choice = { id: e.existingSkillId, name: found?.canonicalName ?? createName, aliases: found?.aliases ?? [] };
        } else {
          throw e;
        }
      }
      setOverrides((o) => ({ ...o, [createFor]: choice }));
      setCreateName(null);
      setCreateFor(null);
    } catch (e) {
      setCreateError(errorMessage(e));
    } finally {
      setCreating(false);
    }
  }

  const problem = run.status === 'error' && run.error instanceof ApiError ? run.error.problem : undefined;
  const retryAfter = typeof problem?.['retryAfterSeconds'] === 'number' ? problem['retryAfterSeconds'] : undefined;
  const failureCost = problem?.['cost'] as ExtractionCost | undefined;
  const failureUsage = problem?.['usage'] as ExtractionUsage | undefined;

  let unavailableReason: string | null = null;
  if (locked) unavailableReason = 'Extraction is disabled for held-out test projects (evaluation integrity).';
  else if (status.isError) unavailableReason = 'AI extraction status could not be loaded. Add skills manually.';
  else if (status.data && !status.data.configured) unavailableReason = 'AI extraction is not configured on the server. Add skills manually.';

  return (
    <Paper variant="outlined" sx={{ p: 3 }} component="section" aria-label="AI skill suggestions">
      <Stack spacing={2}>
        <Typography variant="h6" component="h2">
          AI skill suggestions (optional)
        </Typography>
        <Alert severity="info" variant="outlined">
          “Extract skills” sends only the {sourceLabel} text to Anthropic’s API{status.data?.model ? ` (model ${status.data.model})` : ''}. Use synthetic data
          only. Suggestions are not saved: review each one, and nothing changes until you accept it and click Save.
        </Alert>
        {unavailableReason && <Alert severity="warning">{unavailableReason}</Alert>}

        <Stack direction="row" spacing={2} sx={{ alignItems: 'center' }}>
          <Button variant="outlined" onClick={() => void extract()} disabled={loading || !configured || locked || blank || tooLong}>
            Extract skills
          </Button>
          {loading && (
            <>
              <CircularProgress size={20} aria-label="Extracting skills" />
              <Button onClick={cancel}>Cancel extraction</Button>
            </>
          )}
          {!loading && blank && configured && !locked && <Typography color="text.secondary">Enter {sourceLabel} text first.</Typography>}
          {!loading && tooLong && <Typography color="error">The text is longer than {maxLength} characters.</Typography>}
        </Stack>

        {run.status === 'cancelled' && <Alert severity="info">Cancelled. No suggestions were applied. A request already sent to Anthropic may still be billed.</Alert>}

        {run.status === 'error' && (
          <Alert
            severity="error"
            action={
              <Button color="inherit" size="small" onClick={() => void extract()} disabled={!configured || locked || blank || tooLong}>
                Retry
              </Button>
            }
          >
            {errorMessage(run.error)}
            {retryAfter !== undefined && ` Try again in about ${retryAfter} s.`}
            {failureCost && ` Usage: ${formatUsage(failureUsage)}; ${formatCost(failureCost)}.`}
          </Alert>
        )}

        {run.status === 'done' && (
          <Stack spacing={2}>
            {stale && (
              <Alert
                severity="warning"
                action={
                  <Button color="inherit" size="small" onClick={() => void extract()} disabled={!configured || locked || blank || tooLong}>
                    Re-run
                  </Button>
                }
              >
                The {sourceLabel} text changed after extraction. These suggestions are stale and cannot be accepted. Re-run extraction.
              </Alert>
            )}
            {run.response.suggestions.length === 0 && <Typography color="text.secondary">No supported skills were found in the text.</Typography>}
            <Stack component="ul" spacing={2} sx={{ listStyle: 'none', p: 0, m: 0 }}>
              {run.response.suggestions
                .filter((s) => !rejected[s.id])
                .map((s) => (
                  <SuggestionCard
                    key={s.id}
                    suggestion={s}
                    type={type}
                    stale={stale}
                    accepted={accepted[s.id] === true}
                    override={overrides[s.id]}
                    kindChoice={kinds[s.id]}
                    existingKindOf={existingKindOf}
                    onAccept={(skill) => {
                      if (stale) return;
                      onAccept({ skillId: skill.id, skillName: skill.name, evidence: s.evidence, ...(type === 'project' ? { kind: kinds[s.id] } : {}) });
                      setAccepted((a) => ({ ...a, [s.id]: true }));
                    }}
                    onReject={() => setRejected((r) => ({ ...r, [s.id]: true }))}
                    onOverride={(skill) => setOverrides((o) => ({ ...o, [s.id]: skill }))}
                    onKind={(kind) => setKinds((k) => ({ ...k, [s.id]: kind }))}
                    onCreateRequest={(name) => {
                      setCreateError(null);
                      setCreateName(name);
                      setCreateFor(s.id);
                    }}
                  />
                ))}
            </Stack>
            {run.response.warnings.length > 0 && (
              <Alert severity="info" variant="outlined">
                <Typography variant="body2" sx={{ fontWeight: 600 }}>
                  {run.response.warnings.length} suggestion{run.response.warnings.length === 1 ? ' was' : 's were'} dropped or adjusted by the checks:
                </Typography>
                <Stack component="ul" sx={{ m: 0, pl: 2 }}>
                  {run.response.warnings.map((w, i) => (
                    <Typography component="li" variant="body2" key={`${w.code}-${i}`}>
                      {w.name ? `${w.name}: ` : ''}
                      {w.message}
                    </Typography>
                  ))}
                </Stack>
              </Alert>
            )}
            <Typography variant="caption" color="text.secondary">
              {run.response.provider} · {run.response.model} · prompt {run.response.promptVersion} · {formatUsage(run.response.usage)} · {formatCost(run.response.cost)}
              {run.response.cost.pricingAsOf ? ` (prices as of ${run.response.cost.pricingAsOf})` : ''}
            </Typography>
          </Stack>
        )}
      </Stack>

      <Dialog open={createName !== null} onClose={() => !creating && setCreateName(null)} aria-labelledby="create-skill-title">
        <DialogTitle id="create-skill-title">Create a catalog skill?</DialogTitle>
        <DialogContent>
          <DialogContentText>
            This immediately adds “{createName}” to the shared skill catalog. Unlike accepting a suggestion, this is saved right away, separately from this
            form, and is not undone by Cancel. Afterwards you still need to accept the suggestion and click Save to change this form.
          </DialogContentText>
          {createError && (
            <Alert severity="error" sx={{ mt: 2 }}>
              {createError}
            </Alert>
          )}
        </DialogContent>
        <DialogActions>
          <Button onClick={() => setCreateName(null)} disabled={creating}>
            Cancel
          </Button>
          <Button variant="contained" onClick={() => void confirmCreate()} disabled={creating}>
            Create catalog skill
          </Button>
        </DialogActions>
      </Dialog>
    </Paper>
  );
}
