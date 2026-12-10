import { alpha, createTheme } from '@mui/material/styles';

// Forest & ivory visual identity (UI_SPEC; D100). This file is the single source of the palette and typography; components use
// theme tokens or the `brand` constants below. Status colors (success, warning, error, info) keep their conventional Material UI hues
// (with the contrast adjustments noted below), and the matching-strategy colors stay in pages/evaluation/evaluationView.ts.
export const brand = {
  navBackground: '#263E35',
  navText: '#F5F4E9',
  navActive: '#C5D9A9',
  primary: '#376B50',
  primaryDark: '#2B5942',
  background: '#F6F5EF',
  surface: '#FFFEFA',
  text: '#283A31',
  textSecondary: '#666E61',
  divider: '#E0E3D6',
  tint: '#EAF0E3',
  footer: '#EDEFE6',
  /** Boundary of form controls: the decorative divider is too faint for an interactive outline (3.75:1 on surfaces). */
  controlOutline: '#7D8677',
  /** Decorative "other people" icons on the Evaluation page (the former cool gray, warmed). */
  mutedIcon: '#9BA294',
} as const;

export const headingFont = '"Manrope Variable", Manrope, system-ui, -apple-system, BlinkMacSystemFont, sans-serif';
export const bodyFont = '"Inter Variable", Inter, system-ui, -apple-system, BlinkMacSystemFont, sans-serif';

const heading = { fontFamily: headingFont, fontWeight: 700 } as const;

const base = createTheme({
  palette: {
    primary: { main: brand.primary, dark: brand.primaryDark, contrastText: '#FFFFFF' },
    secondary: { main: brand.navBackground, contrastText: brand.navText },
    background: { default: brand.background, paper: brand.surface },
    text: { primary: brand.text, secondary: brand.textSecondary },
    divider: brand.divider,
    // Accessibility-only adjustments to the default status colors (hues unchanged): text on filled chips must reach 4.5:1, so
    // light fills get dark text; filled info chips use Material light blue 800 (white 4.8:1); warning text uses a deeper amber
    // (5.4:1 on surfaces; the default #e65100 is 3.8:1).
    contrastThreshold: 4.5,
    info: { main: '#0277bd' },
    warning: { main: '#ed6c02', dark: '#b54708' },
    action: {
      hover: alpha(brand.primary, 0.06),
      selected: alpha(brand.primary, 0.1),
      focus: alpha(brand.primary, 0.12),
    },
  },
  shape: { borderRadius: 6 },
  typography: {
    fontFamily: bodyFont,
    h1: heading,
    h2: heading,
    h3: { ...heading, letterSpacing: '-0.015em' },
    h4: { ...heading, fontSize: '1.875rem', lineHeight: 1.25, letterSpacing: '-0.01em' },
    h5: { ...heading, fontSize: '1.375rem', lineHeight: 1.3 },
    h6: { ...heading, fontSize: '1.25rem', lineHeight: 1.35 },
    subtitle1: { fontWeight: 600, lineHeight: 1.5 },
    subtitle2: { fontWeight: 600 },
    body1: { lineHeight: 1.6 },
    body2: { lineHeight: 1.55 },
    caption: { lineHeight: 1.5 },
    button: { fontWeight: 600, fontSize: '0.875rem', textTransform: 'none', letterSpacing: '0.01em' },
  },
  components: {
    MuiButtonBase: {
      styleOverrides: {
        // Visible keyboard focus on light surfaces (5.7:1 on the page background). The dark header uses the sage outline instead.
        root: { '&.Mui-focusVisible': { outline: `2px solid ${brand.primary}`, outlineOffset: 2 } },
      },
    },
    MuiAppBar: {
      styleOverrides: { root: { backgroundColor: brand.navBackground, color: brand.navText } },
    },
    MuiOutlinedInput: {
      styleOverrides: {
        notchedOutline: { borderColor: brand.controlOutline },
        root: { [`&:hover:not(.Mui-focused):not(.Mui-error):not(.Mui-disabled) .MuiOutlinedInput-notchedOutline`]: { borderColor: brand.text } },
      },
    },
    MuiTableCell: {
      styleOverrides: { head: { fontWeight: 600 } },
    },
  },
});

// Page headings step down on phones (26 px instead of 30 px).
base.typography.h4 = { ...base.typography.h4, [base.breakpoints.down('sm')]: { fontSize: '1.625rem' } };

export const theme = base;
