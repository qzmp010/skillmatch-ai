import { getContrastRatio } from '@mui/material/styles';
import { describe, expect, it } from 'vitest';
import { STRATEGIES } from './pages/evaluation/evaluationView';
import { brand, theme } from './theme';

// Forest & ivory identity (D100): the approved tokens, typography and contrast floors are fixed here.
describe('theme', () => {
  it('uses the approved forest & ivory palette', () => {
    expect(theme.palette.primary.main).toBe('#376B50');
    expect(theme.palette.primary.dark).toBe('#2B5942');
    expect(theme.palette.background).toMatchObject({ default: '#F6F5EF', paper: '#FFFEFA' });
    expect(theme.palette.text).toMatchObject({ primary: '#283A31', secondary: '#666E61' });
    expect(theme.palette.divider).toBe('#E0E3D6');
    expect(brand).toMatchObject({ navBackground: '#263E35', navText: '#F5F4E9', navActive: '#C5D9A9', tint: '#EAF0E3', footer: '#EDEFE6' });
  });

  it('sets Manrope for headings, Inter for everything else, and sentence-case buttons', () => {
    expect(theme.typography.fontFamily).toMatch(/^"Inter Variable", Inter, system-ui/);
    for (const v of ['h3', 'h4', 'h5', 'h6'] as const) expect(theme.typography[v].fontFamily).toMatch(/^"Manrope Variable", Manrope, system-ui/);
    expect(theme.typography.button).toMatchObject({ textTransform: 'none', fontWeight: 600 });
  });

  it('keeps text and control contrast at or above WCAG AA', () => {
    const { primary, background, text } = theme.palette;
    expect(getContrastRatio(text.primary, background.default)).toBeGreaterThanOrEqual(4.5);
    expect(getContrastRatio(text.secondary, background.default)).toBeGreaterThanOrEqual(4.5);
    expect(getContrastRatio(text.secondary, brand.footer)).toBeGreaterThanOrEqual(4.5);
    expect(getContrastRatio(primary.contrastText, primary.main)).toBeGreaterThanOrEqual(4.5);
    expect(getContrastRatio(primary.contrastText, primary.dark)).toBeGreaterThanOrEqual(4.5);
    expect(getContrastRatio(brand.navText, brand.navBackground)).toBeGreaterThanOrEqual(4.5);
    expect(getContrastRatio(brand.navActive, brand.navBackground)).toBeGreaterThanOrEqual(3);
    expect(getContrastRatio(brand.controlOutline, background.paper)).toBeGreaterThanOrEqual(3);
    expect(getContrastRatio(theme.palette.warning.dark, background.paper)).toBeGreaterThanOrEqual(4.5);
    for (const c of ['success', 'error', 'info', 'warning'] as const) {
      expect(getContrastRatio(theme.palette[c].contrastText, theme.palette[c].main), c).toBeGreaterThanOrEqual(4.5);
    }
  });

  it('leaves the matching-strategy colors unchanged', () => {
    expect(STRATEGIES.map((s) => s.color)).toEqual(['#64748B', '#6366F1', '#0D9488']);
  });
});
