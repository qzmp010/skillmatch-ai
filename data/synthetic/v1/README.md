# Synthetic dataset `synthetic-v1`

**Fictional data only.** Every employee, project, employer reference and certification holder is invented for
a technical demonstration. No real people, résumés or personnel records. No sensitive or protected traits.

## Authorship (D22)
Claude Code (AI-assisted, model `claude-opus-5-5`) drafted this dataset in SM-02 (2026-12-08), before any
ranking algorithm existed or ran. The owner reviews it; the evaluation report must disclose AI authorship.
The JSON files are the canonical, versioned artifact. They were generated once from authoring tables by a
throwaway script that only computed deterministic IDs and serialized the records (not committed). Nothing
is generated at runtime.

## Files
| File | Contents |
|---|---|
| `skills.json` | 86 canonical skills with category and 67 aliases (e.g. `JS` → JavaScript, `K8s` → Kubernetes). Java and JavaScript are separate skills; `JS` is never an alias of Java. |
| `employees.json` | 80 fictional profiles: title, department, summary, free-text experience, total years (8 unknown), availability, confirmed skills (optional proficiency 1–4 and years), synthetic certifications. |
| `projects.json` | 15 projects: description, required and preferred skill keys, optional `minimumYears`, `availabilityRequired`, status, dates. |

The development/test split is in `data/evaluation/v1/split.json` (5 dev, 10 test).

- **Identifiers.** Each record has a stable `key` (e.g. `emp-001`, `prj-test-03`, `skill-java`) and an `id`.
  The id is a deterministic UUID: the first 16 bytes of SHA-256(`skillmatch-synthetic-v1:<key>`) with RFC 9562
  version-8 bits (`SkillMatch.Core.Dataset.DeterministicGuid`). Alias and certification row IDs derive from the
  same scheme. `dataset validate` checks every id.
- **Dataset hash.** The SHA-256 is computed over the exact bytes of the three files in order (`SyntheticDataset.ComputeSha256`).
  Any edit changes it, and stale labels are then rejected. `.gitattributes` forces LF line endings.

## Composition (actual)
- Availability: 54 Available, 10 Partial, 7 Unavailable, 9 Unknown. Total years: 1.5–18 known, 8 not stated.
- Areas: Java/payments backend, frontend/accessibility, mobile, AWS/Azure cloud and Terraform, Kubernetes/DevOps/SRE,
  observability, security operations and incident response, identity/SSO, ML/MLOps, NLP/LLM applications, data and
  analytics engineering, QA, enterprise integration.
- Texts are concise: summaries 4–145 characters, experience 29–534 characters, project descriptions 507–787 characters. All are well inside the caps of 1,000 and 4,000.

## Scenario coverage (design intent)
> Reviewer note: to keep your relevance review independent, consider reading this section only **after** you
> finish the blind review CSV. It describes intent, not graded truth.

| Scenario | Examples (project ← employees) |
|---|---|
| Exact structured matches with strong context | prj-test-01 ← emp-001, emp-011; prj-test-04 ← emp-039, emp-041; prj-test-08 ← emp-076 |
| Different terminology for related experience | prj-test-04 ← emp-043 ("container orchestration on OpenShift"); prj-test-03 ← emp-034 (Azure landing zones) |
| Identical structured skills, different context | prj-test-01: emp-001 (ledger) vs emp-002 (HR CRUD), both Java/Spring/PostgreSQL |
| Strong semantic relevance but a missing mandatory skill (ineligible) | prj-test-01 ← emp-014 (Kotlin, no Spring); prj-test-03 ← emp-040 (Terraform described, not listed); prj-test-04 ← emp-044; prj-test-05 ← emp-056; prj-test-06 ← emp-067; prj-test-07 ← emp-075; prj-test-02 ← emp-024 |
| High keyword overlap, weak context (hard negatives) | emp-021, emp-048, emp-079 (keyword-heavy juniors); emp-053 (IT service desk "incidents"); emp-057 (reliability incidents) for prj-test-05; emp-037 (presales) |
| Strong structured match, terse text (semantic may under-rank) | emp-008, emp-047, emp-065, emp-073, emp-035 |
| Baseline ties | Many eligible candidates share identical required/preferred coverage within a project |
| Unknown experience | emp-005, emp-019, emp-035, emp-055, emp-062, emp-065, emp-073, emp-080 |
| Availability states | `availabilityRequired` projects prj-test-02, prj-test-08 exclude strong Partial/Unavailable candidates (e.g. emp-023, emp-063) |
| No eligible candidates | prj-dev-05 (Rust + embedded, ≥ 8 years, Available): near miss emp-066 (6 years) |
| Few eligible | prj-dev-02 (C#/ASP.NET Core, ≥ 3 years): 1 eligible |

Hard negatives and paraphrase/terse profiles appear in roughly equal measure, so the data is not designed
for hybrid ranking to win.

## Eligible pools (eligibility-v1; no scores, no ranking)
Computed by `labels pools` and recorded in `data/evaluation/v1/ineligible-sample.json`:
test pools are 11, 11, 9, 14, 9, 9, 9, 9, 9 and 8 (98 eligible pairs). Dev pools are 13, 1, 3, 4 and 0.

## Live database vs canonical dataset
`seed` never overwrites local edits: changed or archived seeded records are skipped and reported. After
CRUD changes, the dev database can **diverge** from `synthetic-v1`. Check this with `dataset verify-db`.
Formal evaluation (SM-06) must verify a match first, or use a freshly seeded or isolated evaluation database. It must
never evaluate modified records against these labels.
