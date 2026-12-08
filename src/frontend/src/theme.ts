import { createTheme } from '@mui/material/styles';

// Neutral navy/blue enterprise palette (UI_SPEC).
export const theme = createTheme({
  palette: {
    primary: { main: '#1f3a5f' },
    secondary: { main: '#2f6fb0' },
    background: { default: '#f5f7fa' },
  },
  shape: { borderRadius: 6 },
});
