// Mirrors SkillMatch.Core.Extraction.EvidenceText (same rules, same test vectors in evidence.test.ts and
// EvidenceAndValidatorTests.cs). The server is authoritative for extraction; the UI uses these checks to keep
// accepted-but-unsaved AI suggestions honest when the source text or the chosen skill changes.

// The characters .NET char.IsWhiteSpace treats as whitespace (approximately; the server re-checks).
const whitespaceRun = /[\t\n\v\f\r \u0085\u00a0\u1680\u2000-\u200a\u2028\u2029\u202f\u205f\u3000]+/gu;
const letterOrDigit = /[\p{L}\p{Nd}]/u;

/** Collapses whitespace runs to one space and trims. Case is kept. */
export function normalizeEvidence(text: string): string {
  return text.replace(whitespaceRun, ' ').trim();
}

/** Evidence rule: the normalized excerpt is an exact, case-sensitive substring of the normalized source. */
export function isEvidenceInSource(excerpt: string, source: string): boolean {
  const e = normalizeEvidence(excerpt);
  return e.length > 0 && normalizeEvidence(source).includes(e);
}

const isWordChar = (c: string) => letterOrDigit.test(c) || c === '_' || c === '+' || c === '#';

function boundaryBefore(text: string, start: number): boolean {
  if (start === 0) return true;
  const prev = text[start - 1] ?? '';
  if (isWordChar(prev)) return false;
  return !(prev === '.' && start >= 2 && letterOrDigit.test(text[start - 2] ?? ''));
}

function boundaryAfter(text: string, end: number): boolean {
  if (end >= text.length) return true;
  const next = text[end] ?? '';
  if (isWordChar(next)) return false;
  return !(next === '.' && end + 1 < text.length && letterOrDigit.test(text[end + 1] ?? ''));
}

function equalsIgnoreCaseAt(text: string, start: number, needle: string): boolean {
  for (let k = 0; k < needle.length; k++) {
    const a = text[start + k] ?? '';
    const b = needle[k] ?? '';
    if (a !== b && a.toUpperCase() !== b.toUpperCase()) return false;
  }
  return true;
}

/** Mention rule: the excerpt names the skill case-insensitively at punctuation-sensitive token boundaries. */
export function mentions(excerpt: string, name: string): boolean {
  const text = normalizeEvidence(excerpt);
  const needle = normalizeEvidence(name);
  if (needle.length === 0 || text.length < needle.length) return false;
  for (let i = 0; i + needle.length <= text.length; i++) {
    if (equalsIgnoreCaseAt(text, i, needle) && boundaryBefore(text, i) && boundaryAfter(text, i + needle.length)) {
      return true;
    }
  }
  return false;
}

export function mentionsAny(excerpt: string, names: readonly string[]): boolean {
  return names.some((n) => mentions(excerpt, n));
}
