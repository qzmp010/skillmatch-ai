# Evaluation files (`data/evaluation/v1/`)

Versioned files are the source of truth for the split, relevance labels and the ineligible sample (D15).
There are no label or run tables in the database. Nothing here contains baseline, semantic or hybrid scores,
ranks or positions; no ranker existed when these files were written.

| File | Purpose |
|---|---|
| `split.json` | Fixed project IDs: 5 development, 10 held-out test. |
| `ineligible-sample.json` | Per project: eligible/ineligible population counts per gate (`eligibility-v1`) and, for test projects, up to 5 ineligible employees drawn with fixed seed `sm02-v1`. Method: order by SHA-256(`seed|projectId|employeeId`), take the first N. |
| `labels.json` | Canonical relevance judgments (`labels-v1`). |
| `review/` | **Derived working files, gitignored** (review and comparison CSVs). |

## Grades
0 irrelevant · 1 weakly relevant · 2 relevant · 3 highly relevant. Binary relevant = grade ≥ 2.
A missing label means **unjudged**, never grade 0.

## Label rows
`{datasetVersion, projectId, employeeId, pool: eligible|ineligible-sample, grade, proposedGrade, rationale,
status: provisional|reviewed, proposedBy, reviewedBy, reviewedAt, reviewerNotes}`. The file header records
`datasetVersion`, `datasetSha256` and `eligibilityVersion`.

- `proposedGrade` and `rationale` are Claude Code's provisional proposal. They are written once and never overwritten.
- `grade` stays `null` until the owner reviews. It is then the owner's grade, which may differ from the proposal.

## Authorship and status (D22)
Claude Code (model `claude-opus-5-5`) proposed all 148 grades and rationales on 2026-12-08. It read the
project descriptions, requirements and employee profiles, before any matching algorithm existed or ran.
The owner then reviewed every row blind to ranking output (commit `a76493a`, 2026-12-08). **All 148 rows are now
`reviewed` with an owner grade** (`skillmatch labels validate`: reviewed eligible coverage 98/98; reviewed ineligible
sample 50/50). Coverage: every eligible pair of the 10 test projects (98) plus 50 sampled ineligible pairs. Development
projects are intentionally unlabeled; they are never used for metric-based tuning. (Corrected in SM-06, D91: this
section had still described the pre-review state. No label, split, sample or dataset file changed.)

These files are frozen for SM-06 by `data/evaluation/v1/freeze-manifest.json` (written only at Stage 2, after owner
approval; see EVALUATION_PLAN "SM-06 implementation").

## Owner review workflow (blind, fish shell)
Estimated effort: 148 judgments at about 45–60 s each, roughly **2–2.5 hours**. You can work in several sittings,
because pending rows can stay pending.

1. Export the independent-review CSV. It holds project requirements and description, employee profile,
   confirmed skills and eligibility status. It has **no proposed grades, AI rationales, scores or positions**:

   ```fish
   dotnet run --project src/backend/SkillMatch.Cli -- labels export-review
   ```

   This writes `data/evaluation/v1/review/labels-review.csv` (UTF-8 with BOM). Do not open `labels.json` before
   reviewing, because it contains the proposals.
2. Open the CSV in a spreadsheet app. For each row, set `ownerGrade` (0–3), set `reviewStatus` to `reviewed`, and
   optionally write `reviewerNotes`. Leave rows you have not judged as `pending` with a blank grade. Do not edit
   any other column, and do not add, remove or reorder columns. Rows may be re-sorted. Cells starting with a
   leading `'` are a spreadsheet safety guard; this is fine.
3. Save as CSV (comma-separated, UTF-8). Then validate without writing:

   ```fish
   dotnet run --project src/backend/SkillMatch.Cli -- labels import-review --file data/evaluation/v1/review/labels-review.csv --reviewer "Your Name" --dry-run
   ```

4. Import:

   ```fish
   dotnet run --project src/backend/SkillMatch.Cli -- labels import-review --file data/evaluation/v1/review/labels-review.csv --reviewer "Your Name"
   dotnet run --project src/backend/SkillMatch.Cli -- labels validate
   ```

5. To continue later, run `labels export-review` again. Reviewed rows come back pre-filled with your values.
6. **Only after** finishing the review, optionally compare with Claude's proposals:

   ```fish
   dotnet run --project src/backend/SkillMatch.Cli -- labels export-comparison
   ```

   The comparison has `proposedGrade`, `rationale`, `ownerGrade`, `disagreement` (owner − proposed) and your notes.

### Import safety
- **Stale exports are rejected.** Every row carries `exportFormat`, `datasetVersion`, `datasetSha256` and `labelSetId`.
- **Context columns are immutable.** Every immutable column (ids, names, split, requirements, description, profile,
  skills, eligibility) must equal the value regenerated from the current dataset. Only these spreadsheet artifacts
  are tolerated: dropped guard apostrophes, CRLF line breaks, padding, and numeric formats like `2.0`.
- **The file is all-or-nothing.** Keys must be unique and complete, grades valid, and `reviewed` ⇔ grade present.
  Un-reviewing an already reviewed row is rejected. If anything fails, `labels.json` is untouched.
- **Writes are atomic.** The file is written to a temp file and then renamed. A row changes only if your grade, notes
  or status actually changed. Re-importing identical data changes nothing (timestamps included), and the file is not rewritten.

## Dataset hash (`datasetSha256`)
Labels and review exports are bound to the exact dataset bytes by `datasetSha256`
(`SkillMatch.Core.Dataset.SyntheticDataset.ComputeSha256`). The algorithm is a single SHA-256 stream over the three
files of `data/synthetic/v1/`, in this fixed order: `skills.json`, `employees.json`, `projects.json`. For each file
it appends:

1. the UTF-8 file name followed by `\n` (LF, 0x0A),
2. the file's exact raw bytes (no parsing, normalization or BOM handling),
3. one `\n`.

The digest is lowercase hex. For `synthetic-v1` it is
`c04b78f02faa21030096e35dc4d63f2d44eb8b34cd19206af1ea16f06356fe84`. You can recompute it independently from the repository root:

```fish
# fish
cd data/synthetic/v1; for f in skills.json employees.json projects.json; printf '%s\n' $f; cat $f; printf '\n'; end | shasum -a 256; cd -
```

```bash
# bash/zsh
(cd data/synthetic/v1 && for f in skills.json employees.json projects.json; do printf '%s\n' "$f"; cat "$f"; printf '\n'; done | shasum -a 256)
```

Any byte change, including CRLF conversion, changes the hash. `.gitattributes` therefore forces LF for `data/**`.
`dataset validate` reports the hash. `labels validate` and `labels import-review` reject labels or exports whose
`datasetSha256` differs.

## Known limitation
Before the owner's blind review began, the SM-02 implementation completion report disclosed to the owner the aggregate
distribution of provisional proposed grades and one specific provisional judgment. The owner's review is therefore not
fully blind to the AI proposals. The evaluation report must disclose this (PROGRESS, SM-02 final acceptance).

## Ineligible sample
Reviewed ineligible rows estimate whether hard gates exclude relevant people. Report "ineligible but graded ≥ 2"
only as a sampled finding (n of m), never as a population rate. Ineligible rows never enter relevance denominators.
