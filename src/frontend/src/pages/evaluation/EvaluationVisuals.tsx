import Box from '@mui/material/Box';
import Paper from '@mui/material/Paper';
import SvgIcon, { type SvgIconProps } from '@mui/material/SvgIcon';
import Typography from '@mui/material/Typography';
import type { ReactNode } from 'react';
import type { Outcome } from './evaluationView';
import { brand } from '../../theme';

// Small presentational building blocks for the Evaluation page (D94). Lightweight inline SVG only; no charting library.
// Meaning is never carried by colour alone: every bar has a visible label and value, every outcome a symbol and a word.

const icon = (d: string) =>
  function Icon(props: SvgIconProps) {
    return (
      <SvgIcon {...props} aria-hidden>
        <path d={d} />
      </SvgIcon>
    );
  };

export const ChecklistIcon = icon(
  'M9 2h6a1 1 0 011 1v1h2a2 2 0 012 2v14a2 2 0 01-2 2H6a2 2 0 01-2-2V6a2 2 0 012-2h2V3a1 1 0 011-1zm0 2v2h6V4H9zM8 11h2v2H8v-2zm4 0h4v2h-4v-2zm-4 4h2v2H8v-2zm4 0h4v2h-4v-2z',
);
export const SparkleIcon = icon('M11 2l2 6 6 2-6 2-2 6-2-6-6-2 6-2 2-6zm8 11l1 2.8 2.8 1-2.8 1L19 21l-1-2.2-2.8-1 2.8-1L19 13z');
export const MergeIcon = icon('M5 3h2.5v6.2l4.5 4.5 4.5-4.5V3H19v7.2l-5.75 5.75V21h-2.5v-5.05L5 10.2V3z');
export const PersonIcon = icon('M12 12a4 4 0 100-8 4 4 0 000 8zm0 2c-4.4 0-8 2.2-8 5v1h16v-1c0-2.8-3.6-5-8-5z');
export const FolderIcon = icon('M3 6a2 2 0 012-2h5l2 2h7a2 2 0 012 2v10a2 2 0 01-2 2H5a2 2 0 01-2-2V6z');
export const ReviewedIcon = icon('M12 2a10 10 0 100 20 10 10 0 000-20zm-1.2 14.2L6.6 12 8 10.6l2.8 2.8 5.2-5.2 1.4 1.4-6.6 6.6z');
export const ShieldIcon = icon('M12 2l8 3v6c0 5-3.4 9.4-8 11-4.6-1.6-8-6-8-11V5l8-3zm-1.2 13.2l6-6-1.4-1.4-4.6 4.6-2.2-2.2-1.4 1.4 3.6 3.6z');
export const ChevronIcon = icon('M7.4 8.6L12 13.2l4.6-4.6L18 10l-6 6-6-6 1.4-1.4z');

export function Section({ id, title, children, intro }: { id: string; title: string; intro?: ReactNode; children: ReactNode }) {
  return (
    <Paper variant="outlined" component="section" aria-labelledby={id} sx={{ p: { xs: 2.5, md: 3.5 } }}>
      <Typography id={id} variant="h5" component="h2" sx={{ mb: intro ? 1 : 2.5 }}>
        {title}
      </Typography>
      {intro && (
        <Typography color="text.secondary" sx={{ mb: 2.5 }}>
          {intro}
        </Typography>
      )}
      {children}
    </Paper>
  );
}

/** Responsive grid: stacked on small screens, `columns` across from the md breakpoint. */
export function Columns({ columns = 3, children, gap = 2 }: { columns?: number; gap?: number; children: ReactNode }) {
  return <Box sx={{ display: 'grid', gap, gridTemplateColumns: { xs: '1fr', md: `repeat(${columns}, minmax(0, 1fr))` } }}>{children}</Box>;
}

export interface BarRow {
  label: string;
  color: string;
  /** 0–1, or null when the value is unavailable. */
  value: number | null;
  display: string;
}

/** Horizontal bars on a fixed zero-to-100 scale, each with its label and value as text. */
export function StrategyBars({ rows, label, dense = false, labelWidth }: { rows: BarRow[]; label: string; dense?: boolean; labelWidth?: number }) {
  const labelColumn = labelWidth ?? (dense ? 84 : 96);
  return (
    <Box component="ul" aria-label={label} sx={{ listStyle: 'none', p: 0, m: 0, display: 'grid', gap: dense ? 0.75 : 1.25 }}>
      {rows.map((r) => (
        <Box
          component="li"
          key={r.label}
          sx={{
            display: 'grid',
            alignItems: 'center',
            columnGap: 1.5,
            rowGap: 0.5,
            // Phones: label and value on one line, full-width bar below. Larger screens: label | bar | value.
            gridTemplateColumns: { xs: 'minmax(0, 1fr) auto', sm: `${labelColumn}px minmax(0, 1fr) ${dense ? 72 : 80}px` },
            gridTemplateAreas: { xs: '"label value" "bar bar"', sm: '"label bar value"' },
          }}
        >
          <Typography variant="body2" sx={{ fontWeight: 600, gridArea: 'label' }}>
            {r.label}
          </Typography>
          <Box aria-hidden sx={{ gridArea: 'bar', height: dense ? 10 : 16, borderRadius: 8, bgcolor: 'divider', overflow: 'hidden' }}>
            {r.value !== null && <Box sx={{ width: `${Math.max(0, Math.min(1, r.value)) * 100}%`, height: '100%', bgcolor: r.color, borderRadius: 8 }} />}
          </Box>
          <Typography variant="body2" sx={{ gridArea: 'value', fontWeight: 700, textAlign: 'right', fontVariantNumeric: 'tabular-nums' }}>
            {r.display}
          </Typography>
        </Box>
      ))}
    </Box>
  );
}

const outcomeStyle: Record<Outcome, { symbol: string; word: string; bg: string; fg: string }> = {
  improved: { symbol: '▲', word: 'Improved', bg: '#CCFBF1', fg: '#115E59' },
  unchanged: { symbol: '=', word: 'Unchanged', bg: brand.footer, fg: brand.text },
  worse: { symbol: '▼', word: 'Worse', bg: '#FEE2E2', fg: '#991B1B' },
};

export function OutcomeBadge({ outcome }: { outcome: Outcome | null }) {
  if (!outcome) return <Typography variant="body2" color="text.secondary">No comparison</Typography>;
  const o = outcomeStyle[outcome];
  return (
    <Box component="span" sx={{ display: 'inline-flex', alignItems: 'center', gap: 0.75, px: 1, py: 0.25, borderRadius: 4, bgcolor: o.bg, color: o.fg, fontWeight: 600, fontSize: '0.8125rem' }}>
      <span aria-hidden>{o.symbol}</span>
      {o.word}
    </Box>
  );
}

export function OutcomeTile({ outcome, title }: { outcome: Outcome; title: string }) {
  const o = outcomeStyle[outcome];
  return (
    <Box
      component="li"
      aria-label={`${title}: ${o.word.toLowerCase()}`}
      title={title}
      sx={{ width: 44, height: 44, borderRadius: 1.5, bgcolor: o.bg, color: o.fg, display: 'grid', placeItems: 'center', fontWeight: 700, fontSize: '1.1rem', border: `1px solid ${o.fg}33` }}
    >
      <span aria-hidden>{o.symbol}</span>
    </Box>
  );
}
