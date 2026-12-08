import Box from '@mui/material/Box';
import Button from '@mui/material/Button';
import Chip from '@mui/material/Chip';
import Collapse from '@mui/material/Collapse';
import Link from '@mui/material/Link';
import Paper from '@mui/material/Paper';
import Stack from '@mui/material/Stack';
import Table from '@mui/material/Table';
import TableBody from '@mui/material/TableBody';
import TableCell from '@mui/material/TableCell';
import TableHead from '@mui/material/TableHead';
import TableRow from '@mui/material/TableRow';
import Typography from '@mui/material/Typography';
import { useId, useState } from 'react';
import { Link as RouterLink } from 'react-router';
import type { MatchResponse, MatchResult } from '../../api/matches';

/** Display-only rounding. Ranking already happened on unrounded values in the API. */
export const formatScore = (value: number) => value.toFixed(1);
const formatFactor = (value: number) => value.toFixed(2);
const formatPoints = (value: number) => value.toFixed(2);

interface MatchResultRowProps {
  result: MatchResult;
  config: MatchResponse['config'];
}

export function MatchResultRow({ result, config }: MatchResultRowProps) {
  const [open, setOpen] = useState(false);
  const detailsId = useId();
  const c = result.components;
  return (
    <Paper variant="outlined" component="li" sx={{ p: 2, listStyle: 'none' }} aria-label={`Rank ${result.rank}: ${result.displayName}`}>
      <Stack direction={{ xs: 'column', sm: 'row' }} spacing={2} sx={{ justifyContent: 'space-between', alignItems: { sm: 'center' } }}>
        <Stack direction="row" spacing={2} sx={{ alignItems: 'center' }}>
          <Typography variant="h6" component="span" color="text.secondary" sx={{ minWidth: 32 }}>
            #{result.rank}
          </Typography>
          <div>
            <Link component={RouterLink} to={`/employees/${result.employeeId}`} variant="subtitle1">
              {result.displayName}
            </Link>
            <Typography variant="body2" color="text.secondary">
              Availability: {result.availability}
            </Typography>
          </div>
        </Stack>
        <Stack direction="row" spacing={1} sx={{ alignItems: 'center' }}>
          {result.tieSize > 1 && <Chip size="small" variant="outlined" label={`Tied (${result.tieSize})`} />}
          <Typography component="span" sx={{ fontWeight: 600 }}>
            Compatibility {formatScore(result.score)} / 100
          </Typography>
        </Stack>
      </Stack>

      <Box sx={{ display: 'flex', gap: 1, flexWrap: 'wrap', mt: 1.5 }}>
        {result.matchedRequired.map((s) => (
          <Chip key={s.skillId} size="small" color="primary" label={`Required: ${s.name}`} />
        ))}
        {result.matchedPreferred.map((s) => (
          <Chip key={s.skillId} size="small" color="success" variant="outlined" label={`Preferred: ${s.name}`} />
        ))}
        {result.missingPreferred.map((s) => (
          <Chip key={s.skillId} size="small" variant="outlined" label={`Missing preferred: ${s.name}`} />
        ))}
      </Box>

      <Button size="small" sx={{ mt: 1 }} aria-expanded={open} aria-controls={detailsId} onClick={() => setOpen((v) => !v)}>
        {open ? 'Hide score explanation' : 'Show score explanation'}
      </Button>
      <Collapse in={open} id={detailsId} unmountOnExit>
        <Stack spacing={2} sx={{ mt: 1 }}>
          <Table size="small" aria-label={`Score breakdown for ${result.displayName}`}>
            <TableHead>
              <TableRow>
                <TableCell component="th">Component</TableCell>
                <TableCell component="th" align="right">
                  Factor (0–1)
                </TableCell>
                <TableCell component="th" align="right">
                  Weight
                </TableCell>
                <TableCell component="th" align="right">
                  Points
                </TableCell>
              </TableRow>
            </TableHead>
            <TableBody>
              <TableRow>
                <TableCell>Required skills (R)</TableCell>
                <TableCell align="right">{formatFactor(c.required)}</TableCell>
                <TableCell align="right">{config.weights.required}</TableCell>
                <TableCell align="right">{formatPoints(c.contributions.required)}</TableCell>
              </TableRow>
              <TableRow>
                <TableCell>Preferred skills (P)</TableCell>
                <TableCell align="right">{formatFactor(c.preferred)}</TableCell>
                <TableCell align="right">{config.weights.preferred}</TableCell>
                <TableCell align="right">{formatPoints(c.contributions.preferred)}</TableCell>
              </TableRow>
              <TableRow>
                <TableCell>
                  Experience (E): {c.totalYears === null ? 'not recorded' : `${c.totalYears} years`}, target {c.targetYears}
                </TableCell>
                <TableCell align="right">{formatFactor(c.experience)}</TableCell>
                <TableCell align="right">{config.weights.experience}</TableCell>
                <TableCell align="right">{formatPoints(c.contributions.experience)}</TableCell>
              </TableRow>
              <TableRow>
                <TableCell sx={{ fontWeight: 600 }}>Compatibility (not a probability)</TableCell>
                <TableCell />
                <TableCell />
                <TableCell align="right" sx={{ fontWeight: 600 }}>
                  {formatScore(result.score)}
                </TableCell>
              </TableRow>
            </TableBody>
          </Table>
          <Typography variant="body2">{result.explanation}</Typography>
          {result.limitations.length > 0 && (
            <div>
              <Typography variant="subtitle2" component="h4">
                Limitations
              </Typography>
              <Box component="ul" sx={{ m: 0, pl: 3 }}>
                {result.limitations.map((l) => (
                  <Typography component="li" variant="body2" key={l}>
                    {l}
                  </Typography>
                ))}
              </Box>
            </div>
          )}
          {result.evidence.length > 0 && (
            <div>
              <Typography variant="subtitle2" component="h4">
                Evidence (confirmed skills on the profile)
              </Typography>
              <Box component="ul" sx={{ m: 0, pl: 3 }}>
                {result.evidence.map((e) => (
                  <Typography component="li" variant="body2" key={e.skillId}>
                    {e.name} ({e.kind.toLowerCase()}, source {e.source}){e.excerpt ? `: “${e.excerpt}”` : ''}
                  </Typography>
                ))}
              </Box>
            </div>
          )}
        </Stack>
      </Collapse>
    </Paper>
  );
}
