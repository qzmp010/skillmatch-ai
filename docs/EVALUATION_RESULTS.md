# Evaluation

## Overview

SkillMatch AI offers three ways to rank employees for a project:

- **Traditional matching** uses listed skills and years of experience.
- **AI-powered matching** considers how closely an employee's previous work relates to the project.
- **Hybrid matching** combines the two.

The evaluation compared them on the same test projects to see which produces the most suitable recommendations.

## Test data

- 80 fictional employee profiles and 15 fictional projects.
- 5 projects were used during development; 10 were reserved for testing and were never ranked before the final
  evaluation.
- 148 employee–project suitability ratings: every qualified employee for each test project (98), plus a sample of
  employees who didn't qualify (50).

The profiles, projects and initial ratings were AI-drafted. All 148 ratings were then reviewed manually before any test
project was ranked.

## How matching was evaluated

Each approach recommended its top five employees for each of the 10 test projects. The recommendations were compared
with the reviewed ratings using three measures:

- **Suitable top-five recommendations:** the proportion of the first five recommendations rated suitable.
- **Suitable employees found:** the share of all suitable employees that appear in the first five.
- **Ordering score:** how well the five recommendations are ordered by suitability rating, with highly suitable
  employees counting most at the top. 1 is the best possible order for that project; it isn't a percentage.

All three approaches rank only employees who meet the project's requirements.

## Results

Averages across the 10 test projects:

| Matching approach | Suitable top-five recommendations | Suitable employees found | Ordering score |
|---|---:|---:|---:|
| Traditional | 90% | 59.26% | 0.8848 |
| AI-powered | 92% | 61.52% | 0.9214 |
| Hybrid | 94% | 62.35% | 0.9431 |

- Hybrid matching returned 47 suitable recommendations out of 50 top-five positions, compared with 45 for traditional
  matching.
- Hybrid matching improved recommendation ordering in 7 of 10 projects and was worse in none.
- None of the 150 top-five recommendation positions across the three approaches was missing a required skill (nor any
  of the 294 ranked results).

## What the results mean

- **Ordering improved most.** Hybrid matching mainly moved the most suitable people higher within the top five.
- **More suitable recommendations in two projects.** Hybrid increased the number of suitable recommendations in two
  projects (05 and 10). Its main improvement was placing more suitable employees nearer the top.
- **AI-powered matching on its own** scored higher than traditional matching on average, but it was worse than
  traditional matching on all three measures in project 04 and on ordering in projects 06 and 08. Hybrid matching was
  not worse than traditional matching on any measure in any project.
- **Required skills were always met.** Similarity never replaced a required skill, because every approach ranks only qualified
  employees.

## Limitations

- Fictional data, with short profile descriptions that may favor traditional matching.
- Only 10 test projects; differences come down to a few positions. No statistical significance is claimed.
- The initial ratings were AI-drafted. One person reviewed them, after seeing the overall distribution of initial
  ratings and one individual rating, so the review wasn't fully blind.
- The results don't show real-world effectiveness.

## Technical details and saved results

**Per project** (ordering score; suitable top-five recommendations in brackets):

| Project | Qualified | Suitable | Traditional | AI-powered | Hybrid |
|---|---:|---:|---|---|---|
| test-01 | 11 | 8 | 0.925 (5) | 1.000 (5) | 1.000 (5) |
| test-02 | 11 | 10 | 0.916 (4) | 0.926 (4) | 0.926 (4) |
| test-03 | 9 | 7 | 0.802 (4) | 0.834 (4) | 0.883 (4) |
| test-04 | 14 | 12 | 1.000 (5) | 0.804 (4) | 1.000 (5) |
| test-05 | 9 | 6 | 0.723 (4) | 0.859 (5) | 0.844 (5) |
| test-06 | 9 | 6 | 1.000 (5) | 0.984 (5) | 1.000 (5) |
| test-07 | 9 | 7 | 0.991 (5) | 0.991 (5) | 1.000 (5) |
| test-08 | 9 | 7 | 0.935 (4) | 0.884 (4) | 0.935 (4) |
| test-09 | 9 | 9 | 0.778 (5) | 0.949 (5) | 0.859 (5) |
| test-10 | 8 | 7 | 0.779 (4) | 0.984 (5) | 0.984 (5) |

- **Equal scores.** Traditional matching often gives several employees the same score and then orders them by employee
  ID. Averaged over all possible orders of those ties, its ordering score is 0.9013. Against that value, hybrid
  matching still improves ordering by 0.0418, in 7 projects, and is worse in none.
- **Timing** (one machine, warm runs): a median of 22 ms per project for traditional matching and 98 ms for
  AI-powered and hybrid matching together. Ranking used local models only, with no provider fees.
- **Saved results:** `artifacts/evaluation/20261210T072239Z-test-formal-b9dc24b59e98/` (`summary.json`,
  `rankings.csv`, `metrics.csv`, `latency.csv`, `run.log`), never modified. Additional records:
  `artifacts/evaluation/provenance/`.
- **Fixed settings:** `data/evaluation/v1/freeze-manifest.json`, SHA-256
  `2124cffda1beca15d90a1f988be2927ecc0b7776ed3337165fcb5b910e66e498`. The original implementation commit
  `328bbe54692d1ef82cf1d81931266493231b2766` and freeze commit `b9dc24b59e986b634c9dac330fb58abba90b5bd2` are kept in
  a private history archive.

Exact definitions and procedures: [technical reference](EVALUATION_PLAN.md).
