import { render, screen, waitFor } from '@testing-library/react';
import userEvent from '@testing-library/user-event';
import { QueryClient, QueryClientProvider } from '@tanstack/react-query';
import { useState } from 'react';
import { describe, expect, it } from 'vitest';
import { javaSkill, jsSkill, mockApi, problem } from '../test/apiMock';
import { jsonResponse } from '../test/healthFixtures';
import { ProjectSkillsEditor, type ProjectSkillRow } from './ProjectSkillsEditor';
import { SkillAutocomplete, type SelectedSkill } from './SkillAutocomplete';

function withClient(ui: React.ReactNode) {
  const client = new QueryClient({ defaultOptions: { queries: { retry: false } } });
  return render(<QueryClientProvider client={client}>{ui}</QueryClientProvider>);
}

function ProjectSkillsHarness({ initial }: { initial: ProjectSkillRow[] }) {
  const [rows, setRows] = useState(initial);
  return (
    <>
      <ProjectSkillsEditor rows={rows} onChange={setRows} errors={{}} />
      <output data-testid="rows">{JSON.stringify(rows.map((r) => [r.skillName, r.kind]))}</output>
    </>
  );
}

describe('ProjectSkillsEditor', () => {
  it('disables a Required skill in the Preferred search and supports explicit moves', async () => {
    mockApi({ 'GET /api/skills': () => jsonResponse([javaSkill, jsSkill]) });
    withClient(<ProjectSkillsHarness initial={[{ skillId: javaSkill.id, skillName: 'Java', kind: 'Required' }]} />);

    await userEvent.click(screen.getByRole('combobox', { name: 'Add preferred skill' }));
    await userEvent.type(screen.getByRole('combobox', { name: 'Add preferred skill' }), 'ja');
    const javaOption = await screen.findByRole('option', { name: /Java \(also: Java SE\) — already required/ });
    expect(javaOption).toHaveAttribute('aria-disabled', 'true');
    await userEvent.click(screen.getByRole('option', { name: /JavaScript/ }));
    expect(screen.getByTestId('rows')).toHaveTextContent('[["Java","Required"],["JavaScript","Preferred"]]');

    await userEvent.click(screen.getByText('Move to preferred'));
    expect(screen.getByTestId('rows')).toHaveTextContent('[["Java","Preferred"],["JavaScript","Preferred"]]');
  });
});

describe('SkillAutocomplete', () => {
  it('finds skills by alias and offers to add a new skill', async () => {
    let created: unknown = null;
    mockApi({
      'GET /api/skills': (url) => jsonResponse(url.searchParams.get('q') === 'js' ? [jsSkill] : []),
      'POST /api/skills': (_, init) => {
        created = JSON.parse(String(init?.body));
        return jsonResponse({ id: 'cccccccc-cccc-4ccc-8ccc-cccccccccccc', canonicalName: 'Zig', category: null, aliases: [] }, 201);
      },
    });
    const selected: SelectedSkill[] = [];
    withClient(<SkillAutocomplete label="Add skill" excludeIds={[]} onSelect={(s) => selected.push(s)} />);

    await userEvent.type(screen.getByRole('combobox', { name: 'Add skill' }), 'js');
    expect(await screen.findByRole('option', { name: /JavaScript \(also: JS\)/ })).toBeInTheDocument();
    expect(screen.queryByRole('option', { name: /^Java \(/ })).not.toBeInTheDocument();

    await userEvent.clear(screen.getByRole('combobox', { name: 'Add skill' }));
    await userEvent.type(screen.getByRole('combobox', { name: 'Add skill' }), 'Zig');
    await userEvent.click(await screen.findByRole('option', { name: /Add “Zig” as a new skill/ }));
    await waitFor(() => expect(selected).toEqual([{ id: 'cccccccc-cccc-4ccc-8ccc-cccccccccccc', name: 'Zig', aliases: [] }]));
    expect(created).toEqual({ name: 'Zig', category: null });
  });

  it('selects the existing skill when the new name collides (409)', async () => {
    mockApi({
      'GET /api/skills': () => jsonResponse([]),
      'POST /api/skills': () => problem(409, "'golang' already exists as skill 'Go'.", undefined, { existingSkillId: 'dddddddd-dddd-4ddd-8ddd-dddddddddddd' }),
    });
    const selected: SelectedSkill[] = [];
    withClient(<SkillAutocomplete label="Add skill" excludeIds={[]} onSelect={(s) => selected.push(s)} />);
    await userEvent.type(screen.getByRole('combobox', { name: 'Add skill' }), 'golang');
    await userEvent.click(await screen.findByRole('option', { name: /Add “golang”/ }));
    await waitFor(() => expect(selected[0]?.id).toBe('dddddddd-dddd-4ddd-8ddd-dddddddddddd'));
  });
});
