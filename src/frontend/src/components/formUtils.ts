import { ApiError } from '../api/client';

/** Parses an optional numeric text input. Empty → null; invalid → NaN (the server reports the error). */
export function optionalNumber(text: string): number | null {
  const trimmed = text.trim();
  return trimmed === '' ? null : Number(trimmed);
}

export function fieldErrorsOf(error: unknown): Record<string, string[]> {
  return error instanceof ApiError ? error.fieldErrors : {};
}

export function first(errors: Record<string, string[]>, field: string): string | undefined {
  return errors[field]?.join(' ');
}
