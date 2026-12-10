import Autocomplete from '@mui/material/Autocomplete';
import TextField from '@mui/material/TextField';
import { useState } from 'react';
import { ApiError, errorMessage } from '../api/client';
import { createSkill, useSkillSearch, type Skill } from '../api/skills';
import { limits } from '../api/limits';
import { useDebouncedValue } from '../hooks/useDebouncedValue';

export interface SelectedSkill {
  id: string;
  name: string;
  /** Catalog aliases, when known (used to re-check AI evidence against an edited skill choice). */
  aliases?: string[];
}

type Option = { kind: 'skill'; skill: Skill } | { kind: 'create'; name: string };

interface Props {
  label: string;
  excludeIds: string[];
  onSelect: (skill: SelectedSkill) => void;
  /** Explains why some skills cannot be chosen (e.g. already used as Required). */
  disabledReason?: (skillId: string) => string | undefined;
  /** Offer "Add 'X'" to create a new catalog skill (default true; false for filters). */
  allowCreate?: boolean;
}

/**
 * Searches the canonical catalog by name or alias (e.g. "JS" finds JavaScript, never Java) and offers an
 * inline "Add 'X'" option. If the new name already exists as a skill or alias (409), that skill is selected.
 */
export function SkillAutocomplete({ label, excludeIds, onSelect, disabledReason, allowCreate = true }: Props) {
  const [input, setInput] = useState('');
  const [error, setError] = useState<string | null>(null);
  const [creating, setCreating] = useState(false);
  const query = useDebouncedValue(input.trim(), 250);
  const search = useSkillSearch(query);

  const skills = (search.data ?? []).filter((s) => !excludeIds.includes(s.id));
  const exact = (search.data ?? []).some(
    (s) => s.canonicalName.toLowerCase() === query.toLowerCase() || s.aliases.some((a) => a.toLowerCase() === query.toLowerCase()),
  );
  const options: Option[] = skills.map((skill) => ({ kind: 'skill', skill }));
  if (allowCreate && query.length > 0 && !exact && query.length <= limits.skillName && !search.isFetching) {
    options.push({ kind: 'create', name: query });
  }

  async function handle(option: Option | null) {
    setError(null);
    if (!option) {
      return;
    }
    if (option.kind === 'skill') {
      onSelect({ id: option.skill.id, name: option.skill.canonicalName, aliases: option.skill.aliases });
      setInput('');
      return;
    }
    setCreating(true);
    try {
      const created = await createSkill(option.name);
      onSelect({ id: created.id, name: created.canonicalName, aliases: created.aliases });
      setInput('');
    } catch (e) {
      if (e instanceof ApiError && e.status === 409 && e.existingSkillId) {
        const existing = (search.data ?? []).find((s) => s.id === e.existingSkillId);
        onSelect({ id: e.existingSkillId, name: existing?.canonicalName ?? option.name, aliases: existing?.aliases ?? [] });
        setInput('');
      } else {
        setError(errorMessage(e));
      }
    } finally {
      setCreating(false);
    }
  }

  return (
    <Autocomplete<Option>
      options={options}
      value={null}
      inputValue={input}
      onInputChange={(_, value, reason) => {
        if (reason !== 'reset') {
          setInput(value);
        }
      }}
      onChange={(_, option) => void handle(option)}
      filterOptions={(x) => x}
      loading={search.isFetching || creating}
      getOptionLabel={(o) => (o.kind === 'skill' ? o.skill.canonicalName : `Add "${o.name}"`)}
      getOptionDisabled={(o) => (o.kind === 'skill' ? Boolean(disabledReason?.(o.skill.id)) : false)}
      isOptionEqualToValue={(a, b) => (a.kind === 'skill' && b.kind === 'skill' ? a.skill.id === b.skill.id : false)}
      renderOption={(props, o) => {
        const { key, ...rest } = props as typeof props & { key: string };
        if (o.kind === 'create') {
          return (
            <li key={key} {...rest}>
              Add “{o.name}” as a new skill
            </li>
          );
        }
        const reason = disabledReason?.(o.skill.id);
        const aliasText = o.skill.aliases.length > 0 ? ` (also: ${o.skill.aliases.join(', ')})` : '';
        return (
          <li key={key} {...rest}>
            {o.skill.canonicalName}
            {aliasText}
            {reason ? ` — ${reason}` : ''}
          </li>
        );
      }}
      noOptionsText={query ? 'No matching skills' : 'Type to search skills'}
      renderInput={(params) => (
        <TextField {...params} label={label} error={Boolean(error)} helperText={error ?? 'Search by name or alias'} />
      )}
    />
  );
}
