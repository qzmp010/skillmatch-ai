import Box from '@mui/material/Box';
import Container from '@mui/material/Container';
import SvgIcon from '@mui/material/SvgIcon';
import Typography from '@mui/material/Typography';
import { brand } from '../theme';

/** The exact application-wide disclaimer (UI_SPEC, SECURITY). Shown once, in the shared footer. */
export const SYNTHETIC_NOTICE = 'Synthetic demo — advisory recommendations only. Fictional data; no hiring, staffing or other personnel decisions.';

/**
 * Shared footer with the synthetic-data and advisory-use notice (D96). It is part of the page flow (never a fixed overlay):
 * at the bottom of the viewport on short pages and after the content on long pages.
 */
export function AppFooter() {
  return (
    <Box component="footer" sx={{ mt: 'auto', borderTop: 1, borderColor: 'divider', bgcolor: brand.footer }}>
      <Container maxWidth="lg" sx={{ py: 2, display: 'flex', alignItems: 'center', justifyContent: 'center', gap: 1 }}>
        <SvgIcon aria-hidden sx={{ fontSize: 18, color: 'text.secondary', flexShrink: 0 }}>
          <path d="M12 2a10 10 0 100 20 10 10 0 000-20zm1 15h-2v-6h2v6zm0-8h-2V7h2v2z" />
        </SvgIcon>
        <Typography variant="body2" sx={{ color: 'text.primary', textAlign: 'center' }}>
          {SYNTHETIC_NOTICE}
        </Typography>
      </Container>
    </Box>
  );
}
