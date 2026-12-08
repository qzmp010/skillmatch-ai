// Mirrors SkillMatch.Core.Validation.FieldLimits. The server enforces these; the UI shows counters early.
export const limits = {
  displayName: 120,
  title: 120,
  department: 80,
  summary: 1000,
  experienceText: 4000,
  evidence: 500,
  certificationName: 200,
  certificationIssuer: 120,
  projectName: 200,
  projectDescription: 4000,
  skillName: 100,
  maxYears: 60,
  maxMinimumYears: 40,
} as const;

export const availabilityValues = ['Available', 'Partial', 'Unavailable', 'Unknown'] as const;
export type Availability = (typeof availabilityValues)[number];

export const projectStatusValues = ['Draft', 'Active', 'Completed'] as const;
export type ProjectStatus = (typeof projectStatusValues)[number];

export type SkillKind = 'Required' | 'Preferred';
