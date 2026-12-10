import { describe, expect, it } from 'vitest';
import { isEvidenceInSource, mentions, normalizeEvidence } from './evidence';

// Same vectors as tests/SkillMatch.UnitTests/Extraction/EvidenceAndValidatorTests.cs; keep them equal.
const mentionVectors: [string, string, boolean][] = [
  ['Built Java services.', 'Java', true],
  ['Built JavaScript apps.', 'Java', false],
  ['Built JavaScript apps.', 'JavaScript', true],
  ['Wrote C# and C++ code.', 'C', false],
  ['Wrote C# and C++ code.', 'C#', true],
  ['Wrote C# and C++ code.', 'C++', true],
  ['Wrote C and Go tools.', 'C', true],
  ['Used C/C++ daily.', 'C', true],
  ['Built ASP.NET Core APIs.', '.NET', false],
  ['Built .NET 8 APIs.', '.NET', true],
  ['Services on Node.js.', 'Node', false],
  ['Services on Node.js.', 'Node.js', true],
  ['services on node.js', 'Node.js', true],
  ['Worked with   Spring\n Boot', 'spring boot', true],
  ['I used Java.', 'Java', true],
  ['Long ago', 'Go', false],
  ['Tested with C++17', 'C++', false],
  ['', 'Java', false],
  ['Java', '', false],
];

describe('evidence rules (mirror of the backend)', () => {
  it.each(mentionVectors)('mentions(%j, %j) = %s', (excerpt, name, expected) => {
    expect(mentions(excerpt, name)).toBe(expected);
  });

  it('normalizes whitespace and keeps case', () => {
    expect(normalizeEvidence('  Built\n\tJava  services ')).toBe('Built Java services');
  });

  it.each([
    ['Built  Java\n services', 'Built Java services. More text.', true],
    ['built java services', 'Built Java services.', false],
    ['Built Java services', 'Built “Java” services', false],
    ['   ', 'anything', false],
  ] as [string, string, boolean][])('isEvidenceInSource(%j, %j) = %s', (excerpt, source, expected) => {
    expect(isEvidenceInSource(excerpt, source)).toBe(expected);
  });
});
