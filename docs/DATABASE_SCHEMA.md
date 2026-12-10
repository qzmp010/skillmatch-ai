# Database schema

PostgreSQL 17 with the `vector` extension, managed by EF Core migrations (snake_case names). Keys are UUIDs,
timestamps are UTC, and records are archived (`archived_at`) rather than deleted. Matching ignores archived records.

| Table | Stores |
|---|---|
| `employees` | Fictional profiles: `display_name`, `title`, optional `department`, `summary` (≤ 1,000 characters), `experience_text` (≤ 4,000), optional `total_years` (≥ 0), `availability` (Available, Partial, Unavailable, Unknown), timestamps |
| `skills` | The catalog: `canonical_name`, unique `normalized_name`, optional `category` |
| `skill_aliases` | Alternative names for a skill (`skill_id`, unique `normalized_alias`); an alias can't collide with any skill name |
| `employee_skills` | An employee's confirmed skills (key: employee + skill): optional `proficiency` (1–4) and `years`, optional `evidence`, `source` (`manual` or `ai_confirmed`) |
| `employee_certifications` | Fictional certifications: `name`, optional `issuer` and `year` |
| `projects` | `name`, `description` (≤ 4,000), optional `minimum_years` (≥ 0), `availability_required` (boolean, default false; true means only Available employees qualify), `status` (Draft, Active, Completed), optional start and end dates (end ≥ start), timestamps |
| `project_skills` | A project's skills (key: project + skill), `kind` Required or Preferred, optional notes |
| `employee_embeddings` | One vector per employee (`employee_id` key) |
| `project_embeddings` | One vector per project (`project_id` key) |
| `ai_operation_metadata` | AI operation records: operation, provider and model, elapsed time, optional token counts and estimated cost, status or error category, correlation ID. Never raw text or secrets. |

## Embedding tables

Columns: `embedding vector(768)`, `model_id`, `model_digest` (full `sha256:` digest), `template_version`,
`prompt_role` (`document` for employees, `query` for projects), `dimensions` (768), `input_hash` (SHA-256 of the exact
text sent, 64 characters), optional `prompt_eval_count` (≥ 0, set only for single-input requests) and `created_at`
(generation time). Foreign keys cascade on delete. There is no approximate-search index; exact search is used.

The row is the embedding cache. It is outdated, and never used, when its hash, model, digest, template, role or
dimensions differ from the current text and configuration ([AI matching](AI_MATCHING_SPEC.md)). Failures are
reported, never stored as vectors.

## What is not in the database

Suitability ratings, the project split, the sample of ineligible employees, the evaluation settings and evaluation
results are versioned files (`data/evaluation/`, `artifacts/evaluation/<run-id>/`), so they can be reviewed in Git.
A missing rating means not rated; it never means "not suitable". Match results are computed on demand.

## Databases

`skillmatch` (application), `skillmatch_test` (integration tests), `skillmatch_eval` (evaluation runner) and
`skillmatch_e2e` (browser tests) share the same schema and migrations on the local container. The application and the
ordinary CLI commands refuse `skillmatch_eval`, and the test guards accept only their own exact database names.
