import Button from '@mui/material/Button';
import Dialog from '@mui/material/Dialog';
import DialogActions from '@mui/material/DialogActions';
import DialogContent from '@mui/material/DialogContent';
import DialogContentText from '@mui/material/DialogContentText';
import DialogTitle from '@mui/material/DialogTitle';

interface Props {
  open: boolean;
  entityLabel: string;
  name: string;
  busy: boolean;
  onConfirm: () => void;
  onCancel: () => void;
}

/** Archive confirmation. Archiving hides the record from lists and future matching; it is not deleted. */
export function ConfirmArchiveDialog({ open, entityLabel, name, busy, onConfirm, onCancel }: Props) {
  return (
    <Dialog open={open} onClose={busy ? undefined : onCancel} aria-labelledby="archive-dialog-title">
      <DialogTitle id="archive-dialog-title">Archive {entityLabel}?</DialogTitle>
      <DialogContent>
        <DialogContentText>
          “{name}” will be hidden from lists and excluded from matching. The record is kept (not deleted), but it cannot be
          edited or restored from the UI in this release.
        </DialogContentText>
      </DialogContent>
      <DialogActions>
        <Button onClick={onCancel} disabled={busy}>
          Cancel
        </Button>
        <Button onClick={onConfirm} color="error" variant="contained" disabled={busy}>
          {busy ? 'Archiving…' : 'Archive'}
        </Button>
      </DialogActions>
    </Dialog>
  );
}
