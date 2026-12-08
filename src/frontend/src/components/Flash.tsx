import Alert from '@mui/material/Alert';
import Snackbar from '@mui/material/Snackbar';
import { useState } from 'react';
import { useLocation } from 'react-router';

/** Shows a one-off success message passed via navigation state ({ notice }). */
export function Flash() {
  const location = useLocation();
  const notice = (location.state as { notice?: string } | null)?.notice;
  const [dismissedKey, setDismissedKey] = useState<string | null>(null);
  const open = Boolean(notice) && dismissedKey !== location.key;
  return (
    <Snackbar open={open} autoHideDuration={5000} onClose={() => setDismissedKey(location.key)}>
      <Alert severity="success" variant="filled" onClose={() => setDismissedKey(location.key)}>
        {notice}
      </Alert>
    </Snackbar>
  );
}
