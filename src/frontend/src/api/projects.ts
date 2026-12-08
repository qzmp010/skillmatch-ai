import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { apiFetch, toQuery, type PagedResult } from './client';
import type { ProjectStatus, SkillKind } from './limits';

export interface ProjectSkill {
  skillId: string;
  skillName: string;
  kind: SkillKind;
  notes: string | null;
}

export interface Project {
  id: string;
  name: string;
  description: string;
  minimumYears: number | null;
  availabilityRequired: boolean;
  status: ProjectStatus;
  startDate: string | null;
  endDate: string | null;
  skills: ProjectSkill[];
  archivedAt: string | null;
  createdAt: string;
  updatedAt: string;
}

export interface ProjectListItem {
  id: string;
  name: string;
  status: ProjectStatus;
  minimumYears: number | null;
  availabilityRequired: boolean;
  requiredSkills: string[];
  preferredSkills: string[];
  startDate: string | null;
  endDate: string | null;
  archivedAt: string | null;
}

export interface ProjectInput {
  name: string;
  description: string;
  minimumYears: number | null;
  availabilityRequired: boolean;
  status: ProjectStatus;
  startDate: string | null;
  endDate: string | null;
  skills: { skillId: string; kind: SkillKind; notes: string | null }[];
}

export interface ProjectFilters {
  q?: string;
  status?: string;
  page: number;
  pageSize: number;
}

export function useProjects(filters: ProjectFilters) {
  return useQuery({
    queryKey: ['projects', 'list', filters],
    queryFn: ({ signal }) => apiFetch<PagedResult<ProjectListItem>>(`/api/projects${toQuery({ ...filters })}`, { signal }),
    placeholderData: keepPreviousData,
  });
}

export function useProject(id: string | undefined) {
  return useQuery({
    queryKey: ['projects', 'detail', id],
    queryFn: ({ signal }) => apiFetch<Project>(`/api/projects/${id}`, { signal }),
    enabled: Boolean(id),
  });
}

export function useSaveProject(id?: string) {
  const client = useQueryClient();
  return useMutation({
    mutationFn: (input: ProjectInput) =>
      apiFetch<Project>(id ? `/api/projects/${id}` : '/api/projects', {
        method: id ? 'PUT' : 'POST',
        body: JSON.stringify(input),
      }),
    onSuccess: () => client.invalidateQueries({ queryKey: ['projects'] }),
  });
}

export function useArchiveProject() {
  const client = useQueryClient();
  return useMutation({
    mutationFn: (id: string) => apiFetch<void>(`/api/projects/${id}`, { method: 'DELETE' }),
    onSuccess: () => client.invalidateQueries({ queryKey: ['projects'] }),
  });
}
