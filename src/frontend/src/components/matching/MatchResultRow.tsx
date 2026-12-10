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
import { headingFont } from '../../theme';

/** Display-only rounding. Ranking already happened on unrounded values in the API. */
export const formatScore = (value: number) => value.toFixed(1);
const formatFactor = (value: number) => value.toFixed(2);
const formatPoints = (value: number) => value.toFixed(2);
const formatCosine = (value: number) => value.toFixed(3);

export type RowStrategy = 'baseline' | 'hybrid' | 'semantic';

const scoreLabel: Record<RowStrategy, string> = { baseline: 'Compatibility score', hybrid: 'Hybrid score', semantic: 'AI-powered score' };

interface MatchResultRowProps {
  result: MatchResult;
  config: MatchResponse['config'];
  strategy?: RowStrategy;
  /** Displayed baseline ranks (employeeId → rank) for rank-change chips; only employees shown in the baseline column. */
  baselineDisplayed?: Map<string, number>;
  topK?: number;
}

function RankChange({ result, baselineDisplayed, topK }: { result: MatchResult; baselineDisplayed: Map<string, number>; topK: number }) {
  const shown = baselineDisplayed.get(result.employeeId);
  if (shown === undefined) {
    return (
      <Chip
        size="small"
        variant="outlined"
        label={`Traditional rank ${result.ranks.baseline} of ${result.ranks.poolSize} (outside top ${topK})`}
      />
    );
  }
  const delta = shown - result.rank;
  const label = delta > 0 ? `▲ ${delta} vs traditional` : delta < 0 ? `▼ ${-delta} vs traditional` : 'Same rank as traditional';
  return <Chip size="small" variant="outlined" color={delta > 0 ? 'success' : 'default'} label={label} />;
}

export function MatchResultRow({ result, config, strategy = 'baseline', baselineDisplayed, topK = 5 }: MatchResultRowProps) {
  const [open, setOpen] = useState(false);
  const detailsId = useId();
  const c = result.components;
  return (
    <Paper variant="outlined" component="li" sx={{ p: 2, listStyle: 'none' }} aria-label={`Rank ${result.rank}: ${result.displayName}`}>
      <Stack direction={{ xs: 'column', sm: 'row' }} spacing={1} sx={{ justifyContent: 'space-between', alignItems: { sm: 'center' } }}>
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
        <Typography component="span" sx={{ fontFamily: headingFont, fontWeight: 700, fontVariantNumeric: 'tabular-nums' }}>
          {scoreLabel[strategy]} {formatScore(result.score)} / 100
        </Typography>
      </Stack>

      <Box sx={{ display: 'flex', gap: 1, flexWrap: 'wrap', mt: 1 }}>
        {result.tieSize > 1 && <Chip size="small" variant="outlined" label={`Tied (${result.tieSize})`} />}
        {strategy !== 'baseline' && baselineDisplayed && <RankChange result={result} baselineDisplayed={baselineDisplayed} topK={topK} />}
      </Box>

      <Box sx={{ display: 'flex', gap: 1, flexWrap: 'wrap', mt: 1 }}>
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
          {(result.hybrid || result.semantic) && (
            <Table size="small" aria-label={`Hybrid breakdown for ${result.displayName}`}>
              <TableHead>
                <TableRow>
                  <TableCell component="th">Part</TableCell>
                  <TableCell component="th" align="right">
                    Score (0–100)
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
                {result.hybrid && (
                  <TableRow>
                    <TableCell>Traditional compatibility (B)</TableCell>
                    <TableCell align="right">{formatScore(result.structuredScore)}</TableCell>
                    <TableCell align="right">{result.hybrid.structuredWeight}</TableCell>
                    <TableCell align="right">{formatPoints(result.hybrid.structuredPoints)}</TableCell>
                  </TableRow>
                )}
                {result.semantic && (
                  <TableRow>
                    <TableCell>AI-powered similarity (S); cosine {formatCosine(result.semantic.cosineSimilarity)}</TableCell>
                    <TableCell align="right">{formatScore(result.semantic.points)}</TableCell>
                    <TableCell align="right">{result.hybrid ? result.hybrid.semanticWeight : '—'}</TableCell>
                    <TableCell align="right">{result.hybrid ? formatPoints(result.hybrid.semanticPoints) : '—'}</TableCell>
                  </TableRow>
                )}
                {result.hybrid && (
                  <TableRow>
                    <TableCell sx={{ fontWeight: 600 }}>Hybrid (not a probability)</TableCell>
                    <TableCell />
                    <TableCell />
                    <TableCell align="right" sx={{ fontWeight: 600 }}>
                      {formatScore(result.hybrid.score)}
                    </TableCell>
                  </TableRow>
                )}
              </TableBody>
            </Table>
          )}
          <Table size="small" aria-label={`Score breakdown for ${result.displayName}`}>
            <TableHead>
              <TableRow>
                <TableCell component="th">Structured component</TableCell>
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
                <TableCell sx={{ fontWeight: 600 }}>{strategy === 'baseline' ? 'Compatibility score (not a probability)' : 'Traditional compatibility B (not a probability)'}</TableCell>
                <TableCell />
                <TableCell />
                <TableCell align="right" sx={{ fontWeight: 600 }}>
                  {formatScore(result.structuredScore)}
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
