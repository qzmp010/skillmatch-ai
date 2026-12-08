import Button from '@mui/material/Button';
import Stack from '@mui/material/Stack';
import TextField from '@mui/material/TextField';
import Typography from '@mui/material/Typography';
import { limits } from '../api/limits';

export interface CertificationRow {
  name: string;
  issuer: string;
  year: string;
}

interface Props {
  rows: CertificationRow[];
  onChange: (rows: CertificationRow[]) => void;
  errors: Record<string, string[]>;
}

/** Simple repeatable rows for synthetic certifications. */
export function CertificationRowsEditor({ rows, onChange, errors }: Props) {
  const update = (index: number, patch: Partial<CertificationRow>) =>
    onChange(rows.map((row, i) => (i === index ? { ...row, ...patch } : row)));
  return (
    <Stack spacing={2}>
      {rows.length === 0 && <Typography color="text.secondary">No certifications.</Typography>}
      {errors['certifications'] && <Typography color="error">{errors['certifications'].join(' ')}</Typography>}
      {rows.map((row, i) => {
        const err = (field: string) => errors[`certifications[${i}].${field}`]?.join(' ');
        return (
          <Stack key={i} direction={{ xs: 'column', md: 'row' }} spacing={2}>
            <TextField
              label={`Certification ${i + 1} name`}
              value={row.name}
              onChange={(e) => update(i, { name: e.target.value })}
              error={Boolean(err('name')) || row.name.length > limits.certificationName}
              helperText={err('name')}
              required
              sx={{ flex: 2 }}
            />
            <TextField
              label="Issuer (optional)"
              value={row.issuer}
              onChange={(e) => update(i, { issuer: e.target.value })}
              error={Boolean(err('issuer'))}
              helperText={err('issuer')}
              sx={{ flex: 1 }}
            />
            <TextField
              label="Year (optional)"
              type="number"
              value={row.year}
              onChange={(e) => update(i, { year: e.target.value })}
              error={Boolean(err('year'))}
              helperText={err('year')}
              sx={{ width: 140 }}
            />
            <Button color="error" onClick={() => onChange(rows.filter((_, j) => j !== i))} aria-label={`Remove certification ${i + 1}`}>
              Remove
            </Button>
          </Stack>
        );
      })}
      <div>
        <Button variant="outlined" onClick={() => onChange([...rows, { name: '', issuer: '', year: '' }])}>
          Add certification
        </Button>
      </div>
    </Stack>
  );
}
