# Evaluation: technical reference

This reference describes exactly how the evaluation was run, for anyone checking or repeating it. The findings are in
[Evaluation](EVALUATION_RESULTS.md).

<a id="research-and-data"></a>

## Data and ratings

Older records call this section "Research and data".

- **Dataset** `synthetic-v1` (`data/synthetic/v1/`): 80 profiles, 15 projects, 86 skills and 67 aliases, with
  deterministic IDs. Its SHA-256 identifies the version.
- **Development and test projects** (`data/evaluation/v1/split.json`): 5 development projects and 10 test projects, each test project with 8–14
  qualified employees. The application refuses to match test projects.
- **Ratings** (`data/evaluation/v1/labels.json`): 0 not suitable, 1 weakly suitable, 2 suitable, 3 highly suitable.
  "Suitable" means 2 or more; a missing rating means not rated, never 0. Every qualified employee of each test project
  was rated (98), plus up to 5 employees per test project who did not qualify (50), chosen with seed `sm02-v1` by
  SHA-256(`seed|projectId|employeeId`).
- **Data preparation:** Claude Code drafted the dataset and proposed the initial ratings with reasons before any matching code
  existed. The owner then reviewed all 148 ratings without seeing any ranking and could change any of them; see
  `data/evaluation/README.md`.

## Measures (`metrics-v1`)

K = 5; suitable means a rating of 2 or more.

- **Precision@5** = suitable employees in the top 5 ÷ 5.
- **Recall@5** = suitable employees in the top 5 ÷ all suitable qualified employees (undefined if there are none).
- **NDCG@5** = DCG@5 ÷ ideal DCG@5, with gain 2^rating − 1 and discount 1/log2(rank + 1) (undefined if the ideal is 0).
- **Required-skill check** = returned results missing a required skill ÷ results returned.

Averages are taken across projects, excluding undefined values (none occurred). For equal scores, each position held by
a group of tied employees receives the group's average gain and relevance: the expected result over all orders.

<a id="freeze"></a>

## Evaluation settings

Older records call this section "Freeze".


Before the test projects were ranked, the data, ratings, split, sample, settings and the 131 files that affect the
results were recorded with their hashes in `data/evaluation/v1/freeze-manifest.json`. The manifest was committed alone
(commit F) on top of the implementation (commit C). Nothing was changed afterwards; any change would require a new
evaluation version.

<a id="sm-06-implementation"></a>

## Evaluation tool

Older records call this section "SM-06 implementation".

- The command-line tool (`evaluate ...`) used only the separate `skillmatch_eval` database, seeded from the canonical
  data and strictly verified. The application refuses that database.
- Only this tool could rank test projects, and only after explicit confirmation and full verification: HEAD = F, F
  differs from C only by the manifest, a clean tree, a build matching HEAD, every recorded hash and setting, and no
  existing test-project vectors.
- The final run was executed from a clean Release build of F made in a temporary clone, which recorded the assembly
  hashes. Each test project's vector was generated once; an AI-powered failure would have failed the run.
- Timing used 5 warm repetitions per project in alternating order (median, and nearest-rank P95).
- Results were written once to `artifacts/evaluation/<run-id>/` and are never overwritten.

## Repeating the evaluation

The published history was rewritten, so commits C and F are not in this repository and the tool's checks can't pass
here. A reproduction has not been carried out. It would need:

- **The original history:** the private bundle `~/Documents/Development/skillmatch-ai-archive/skillmatch-ai-original.bundle`,
  checked out at F (`b9dc24b59e986b634c9dac330fb58abba90b5bd2`), which includes `scripts/evaluation-clean-run.sh`.
- **The original results:** `--reproduce` reads `artifacts/evaluation/20261210T072239Z-test-formal-b9dc24b59e98/summary.json`
  from that checkout. The results were committed after F, so they must be copied in without making the working tree
  unclean (for example by listing the folder in `.git/info/exclude`). This step hasn't been tested.
- **The evaluation database:** `skillmatch_eval` with the original 80 employee and 10 test-project vectors, whose
  fingerprints must match those recorded in `summary.json`.
- **The pinned embedding model** in Ollama and the connection string in .NET user-secrets.

```fish
git clone ~/Documents/Development/skillmatch-ai-archive/skillmatch-ai-original.bundle skillmatch-ai-original
cd skillmatch-ai-original; git switch --detach b9dc24b59e986b634c9dac330fb58abba90b5bd2
bash scripts/evaluation-clean-run.sh (git rev-parse HEAD) -- evaluate run --split test --confirm-held-out-evaluation --reproduce 20261210T072239Z-test-formal-b9dc24b59e98
```

A reproduction is labeled as such and leaves the original results unchanged.
