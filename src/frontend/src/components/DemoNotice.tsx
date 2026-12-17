import Typography from '@mui/material/Typography';
import { isDemoMode } from '../config';

export function DemoNotice() {
  return isDemoMode() ? <Typography color="text.secondary">You’re viewing an online demo, so editing is turned off.</Typography> : null;
}
