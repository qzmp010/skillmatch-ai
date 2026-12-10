import AppBar from '@mui/material/AppBar';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import Container from '@mui/material/Container';
import Toolbar from '@mui/material/Toolbar';
import Typography from '@mui/material/Typography';
import { alpha } from '@mui/material/styles';
import { Suspense } from 'react';
import { NavLink, Outlet } from 'react-router';
import { brand, headingFont } from '../theme';
import { AppFooter } from './AppFooter';
import { LoadingState } from './QueryState';

export const navItems = [
  { to: '/employees', label: 'Employees' },
  { to: '/projects', label: 'Projects' },
  { to: '/compare', label: 'Compare matches' },
  { to: '/evaluation', label: 'Evaluation' },
  { to: '/status', label: 'System status' },
] as const;

/**
 * Shared layout: navigation bar, page content and the footer notice in a flex column, so the footer sits at the bottom of short
 * pages and after the content on long ones. Lazily loaded pages suspend inside `main`, keeping the header and footer visible.
 */
export function AppLayout() {
  return (
    <Box sx={{ minHeight: '100vh', display: 'flex', flexDirection: 'column', bgcolor: 'background.default' }}>
      <AppBar position="sticky" elevation={0}>
        <Toolbar component="nav" aria-label="Main navigation" sx={{ columnGap: 0.5, rowGap: 0.5, flexWrap: 'wrap', py: { xs: 1, md: 0 } }}>
          <Typography component="span" sx={{ mr: { xs: 1, md: 3 }, fontFamily: headingFont, fontWeight: 800, fontSize: '1.3125rem', letterSpacing: '-0.015em' }}>
            SkillMatch AI
          </Typography>
          {navItems.map((item) => (
            <Button
              key={item.to}
              component={NavLink}
              to={item.to}
              color="inherit"
              sx={{
                fontWeight: 500,
                px: 1.25,
                borderRadius: 1,
                '&:hover': { bgcolor: alpha(brand.navText, 0.1) },
                // Sage active bar (7.6:1 on the header) and a sage focus outline: the forest outline is too faint on this background.
                '&.active': { fontWeight: 600, boxShadow: `inset 0 -3px 0 ${brand.navActive}`, borderBottomLeftRadius: 0, borderBottomRightRadius: 0 },
                '&.Mui-focusVisible': { outlineColor: brand.navActive },
              }}
            >
              {item.label}
            </Button>
          ))}
        </Toolbar>
      </AppBar>
      <Container component="main" maxWidth="lg" sx={{ py: { xs: 3, md: 4 }, flex: 1 }}>
        <Suspense fallback={<LoadingState label="Loading…" />}>
          <Outlet />
        </Suspense>
      </Container>
      <AppFooter />
    </Box>
  );
}
