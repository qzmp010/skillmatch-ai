import AppBar from '@mui/material/AppBar';
import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import Container from '@mui/material/Container';
import Toolbar from '@mui/material/Toolbar';
import Typography from '@mui/material/Typography';
import { Suspense } from 'react';
import { NavLink, Outlet } from 'react-router';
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
        <Toolbar component="nav" aria-label="Main navigation" sx={{ gap: 1, flexWrap: 'wrap' }}>
          <Typography variant="h6" component="span" sx={{ mr: 3, fontWeight: 600 }}>
            SkillMatch AI
          </Typography>
          {navItems.map((item) => (
            <Button
              key={item.to}
              component={NavLink}
              to={item.to}
              color="inherit"
              sx={{ textTransform: 'none', fontSize: '0.95rem', '&.active': { textDecoration: 'underline', textUnderlineOffset: 6 } }}
            >
              {item.label}
            </Button>
          ))}
        </Toolbar>
      </AppBar>
      <Container component="main" maxWidth="lg" sx={{ py: 4, flex: 1 }}>
        <Suspense fallback={<LoadingState label="Loading…" />}>
          <Outlet />
        </Suspense>
      </Container>
      <AppFooter />
    </Box>
  );
}
