import { keepPreviousData, useMutation, useQuery, useQueryClient } from '@tanstack/react-query';
import { apiFetch, toQuery, type PagedResult } from './client';
import type { Availability } from './limits';

export interface EmployeeSkill {
  skillId: string;
  skillName: string;
  proficiency: number | null;
  years: number | null;
  evidence: string | null;
  source: string;
}

export interface Certification {
  name: string;
  issuer: string | null;
  year: number | null;
}

export interface Employee {
  id: string;
  displayName: string;
  title: string;
  department: string | null;
  summary: string;
  experienceText: string;
  totalYears: number | null;
  availability: Availability;
  skills: EmployeeSkill[];
  certifications: Certification[];
  archivedAt: string | null;
  createdAt: string;
  updatedAt: string;
}

export interface EmployeeListItem {
  id: string;
  displayName: string;
  title: string;
  department: string | null;
  totalYears: number | null;
  availability: Availability;
  skills: string[];
  archivedAt: string | null;
}

export interface EmployeeInput {
  displayName: string;
  title: string;
  department: string | null;
  summary: string;
  experienceText: string;
  totalYears: number | null;
  availability: Availability;
  skills: { skillId: string; proficiency: number | null; years: number | null; evidence: string | null; source: string }[];
  certifications: Certification[];
}

export interface EmployeeFilters {
  q?: string;
  availability?: string;
  skillId?: string;
  page: number;
  pageSize: number;
}

export function useEmployees(filters: EmployeeFilters) {
  return useQuery({
    queryKey: ['employees', 'list', filters],
    // API pages are 1-based.
    queryFn: ({ signal }) => apiFetch<PagedResult<EmployeeListItem>>(`/api/employees${toQuery({ ...filters })}`, { signal }),
    placeholderData: keepPreviousData,
  });
}

export function useEmployee(id: string | undefined) {
  return useQuery({
    queryKey: ['employees', 'detail', id],
    queryFn: ({ signal }) => apiFetch<Employee>(`/api/employees/${id}`, { signal }),
    enabled: Boolean(id),
  });
}

export function useSaveEmployee(id?: string) {
  const client = useQueryClient();
  return useMutation({
    mutationFn: (input: EmployeeInput) =>
      apiFetch<Employee>(id ? `/api/employees/${id}` : '/api/employees', {
        method: id ? 'PUT' : 'POST',
        body: JSON.stringify(input),
      }),
    onSuccess: () => client.invalidateQueries({ queryKey: ['employees'] }),
  });
}

export function useArchiveEmployee() {
  const client = useQueryClient();
  return useMutation({
    mutationFn: (id: string) => apiFetch<void>(`/api/employees/${id}`, { method: 'DELETE' }),
    onSuccess: () => client.invalidateQueries({ queryKey: ['employees'] }),
  });
}
