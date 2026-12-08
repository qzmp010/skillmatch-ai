import { useQuery } from '@tanstack/react-query';
import { apiFetch, toQuery } from './client';

export interface Skill {
  id: string;
  canonicalName: string;
  category: string | null;
  aliases: string[];
}

export function searchSkills(q: string, signal?: AbortSignal): Promise<Skill[]> {
  return apiFetch<Skill[]>(`/api/skills${toQuery({ q })}`, { signal });
}

export function createSkill(name: string, category?: string): Promise<Skill> {
  return apiFetch<Skill>('/api/skills', { method: 'POST', body: JSON.stringify({ name, category: category ?? null }) });
}

export function useSkillSearch(q: string) {
  return useQuery({
    queryKey: ['skills', q],
    queryFn: ({ signal }) => searchSkills(q, signal),
    staleTime: 30_000,
  });
}
