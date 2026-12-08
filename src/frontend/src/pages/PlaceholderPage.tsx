import Paper from '@mui/material/Paper';
import Typography from '@mui/material/Typography';

interface PlaceholderPageProps {
  title: string;
  milestone: string;
}

/** Honest placeholder: the screen is not implemented yet. No sample data is shown. */
export function PlaceholderPage({ title, milestone }: PlaceholderPageProps) {
  return (
    <Paper variant="outlined" sx={{ p: 3 }}>
      <Typography variant="h4" component="h1" gutterBottom>
        {title}
      </Typography>
      <Typography color="text.secondary">Not implemented yet — planned for {milestone}.</Typography>
    </Paper>
  );
}
