import Alert from '@mui/material/Alert';

/** Persistent header notice required by UI_SPEC / SECURITY. */
export function SyntheticNotice() {
  return (
    <Alert severity="info" variant="filled" role="note" sx={{ borderRadius: 0, py: 0 }}>
      Synthetic demo — advisory recommendations only. Fictional data; no hiring, staffing or other personnel
      decisions.
    </Alert>
  );
}
