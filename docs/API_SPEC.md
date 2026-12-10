# API reference

All endpoints are under `/api` on `http://127.0.0.1:5080` (the Vite dev server proxies `/api`). JSON uses camelCase
and UUID IDs. The generated OpenAPI document (`/openapi/v1.json`) is the definitive contract.

**Errors** are ProblemDetails, often with a machine-readable `code`: 400 invalid input (validation errors use
camelCase field paths such as `skills[1].skillId`), 404 not found, 409 conflict, 503 dependency unavailable. Malformed
or wrongly typed JSON returns 400 in every environment; unexpected failures return 500 without details. Secrets and
stack traces are never returned.

## Endpoints

| Method | Path | Purpose |
|---|---|---|
| GET | /health | Database, Ollama and model identity, cached embedding check, Claude configured (no Claude call) |
| POST | /health/embedding-verification | Re-run the embedding model check |
| GET, POST | /employees | List, create |
| GET, PUT, DELETE | /employees/{id} | Detail, update, archive |
| GET, POST | /projects | List, create |
| GET, PUT, DELETE | /projects/{id} | Detail, update, archive |
| GET, POST | /skills | Search, add a canonical skill |
| POST | /skills/{id}/aliases | Add an alias |
| POST | /matches | Rank employees for a project |
| GET | /matches/options | Matching versions, strategies and locked projects |
| POST | /embeddings/refresh | Create missing or outdated embeddings |
| POST | /ai/extract-skills | Suggest skills from text (nothing is saved) |
| GET | /ai/status | Extraction configuration and limits (no Claude call) |
| GET | /evaluations, /evaluations/{runId}, /evaluations/extraction-smoke | Read evaluation results |

There are no endpoints that run an evaluation, reset data or assign people.

## Health

`GET /health` reports database reachability, the pgvector version and pending migrations; Ollama reachability and
whether the installed model digest matches the pinned one (a cheap `/api/tags` call); the cached embedding check
(made at startup or by `POST /health/embedding-verification`, never on ordinary polls) with its time; and whether
Claude is configured (key and model present). `status` is `ok`, `degraded` (for example Ollama down) or `unhealthy`
(database unreachable, HTTP 503).

## Employees, projects and skills

- **Employee:** `id, displayName, title, department?, summary (≤ 1,000), experienceText (≤ 4,000), totalYears?,
  availability (Available|Partial|Unavailable|Unknown), skills[{skillId, proficiency?, years?, evidence?, source:
  manual|ai_confirmed}], certifications[{name, issuer?, year?}]`.
- **Project:** `id, name, description (≤ 4,000), minimumYears?, availabilityRequired (default false), status
  (Draft|Active|Completed), startDate?, endDate?, skills[{skillId, kind: Required|Preferred}]`.
- Text over a limit is rejected with "at most N characters (got M)", never truncated. Unknown skill IDs are 400 field
  errors. An `ai_confirmed` skill needs evidence that appears in the submitted experience text and names the skill
  or an alias (400 on `skills[i].evidence`).
- **Lists:** `GET /employees?q&availability&skillId&includeArchived&page&pageSize` and
  `GET /projects?q&status&includeArchived&page&pageSize` return `{items, total, page, pageSize}` (pageSize 1–100).
  Archived records are hidden unless `includeArchived=true`. Employee `q` matches name, title, or any skill whose name
  or alias contains the query (`q=js` finds Node.js, never Java); this never affects required-skill checks.
- Create returns 201 with `Location`. `DELETE` archives (204, idempotent). Updating an archived record returns 409.
  There is no unarchive.
- **Skills:** `GET /skills?q=` returns up to 50 `{id, canonicalName, category, aliases[]}`, exact matches first.
  `POST /skills {name, category?}` and `POST /skills/{id}/aliases {alias}` return 201, or 409 with
  `existingSkillId` on any name or alias collision.

## Matching

**Request:** `POST /matches {projectId, strategy, topK?}`. `strategy` is `baseline` (traditional), `semantic`
(AI-powered), `hybrid` or `compare`; `topK` is 1–20 (default 5). `structuredWeight` is always rejected with 400; the
hybrid weight is fixed at 0.60.

**Checks, in order:** validation (400); projects reserved for testing (409 `heldOutProjectLocked`, or 503
`heldOutGuardUnavailable` when the split file is invalid, both before any data is loaded); unknown project (404);
archived project (409 `projectArchived`). Project status doesn't restrict matching.

**Response:** `requestedStrategy, effectiveStrategy, status, warnings, projectId, projectName, candidateCount,
eligibleCount, excludedCount, excludedByGate{missingRequiredSkill, experienceUnknown, experienceBelowMinimum,
availabilityNotAvailable}, config{scoringVersion, eligibilityVersion, weights, targetYears, structuredWeight, k, model?,
modelDigest?, templateVersion?}, timing{totalMs, scoringMs, embeddingMs?, retrievalMs?}, embedding?, results[]`.

- `excludedCount` counts unique employees; gate counts can overlap. Archived employees aren't in the pool.
- `status` is `ok`, `noEligibleCandidates` (200 with empty results), `fallback` (hybrid only) or, for compare,
  `semanticUnavailable`.
- **Each result:** `employeeId, displayName, rank, score, structuredScore, semanticScore?, availability, tieSize,
  components{required, preferred, experience, targetYears, totalYears, contributions}, matchedRequired,
  matchedPreferred, missingPreferred, evidence[{skillId, name, kind, source, excerpt}], explanation, limitations[]`.
  AI-powered and hybrid results add `semantic{cosineDistance, cosineSimilarity, score, points}`,
  `hybrid{structuredWeight, semanticWeight, structuredPoints, semanticPoints, score}` and
  `ranks{baseline, semantic, hybrid, poolSize}`.
- `score` is 100·B, 100·S or 100·H for the strategy; `structuredScore` is always 100·B. Scores are unrounded.
- **`embedding`** (AI-powered, hybrid, compare): `model, modelDigest, templateVersion, dimensions, generated, reused,
  failed, generationRequests, identityRequests, promptEvalCountTotal, snapshotRetried, failures[{entityType, entityId,
  category}], note`. `identityRequests` is 2 when vectors were generated, 1 for a cached request, and 0 for
  traditional and zero-eligible requests.
- **Compare** returns `columns{baseline, hybrid, semantic}`, each `{strategy, status: ok|noEligibleCandidates|unavailable,
  warnings, results}`, from one snapshot; top-level `results` is empty. If embeddings can't be completed, the
  traditional column stays valid and the others are `unavailable`.
- **Hybrid fallback:** `effectiveStrategy: baseline`, `status: fallback`, traditional results and a warning naming
  the failures. An AI-powered-only failure returns 503 `semanticUnavailable`.
- With zero eligible employees, no provider call is made.

`GET /matches/options` returns `{scoringVersion, eligibilityVersion, defaultTopK, maxTopK, strategies[{name, available,
note}], heldOutGuard{enabled, status: valid|invalid, error, lockedProjectIds}, embedding{model, modelDigest,
templateVersion, dimensions, structuredWeight, verificationStatus, verifiedAt}}` without calling Ollama.

## Embeddings

`POST /embeddings/refresh {entityType?: employee|project, entityId?}`. Omitting both refreshes all non-archived
employees and projects not reserved for testing. Response: `{requested, generated, reused, failed, generationRequests,
identityRequests, promptEvalCountTotal, providerFailure, elapsedMs, identity, results[{entityType, entityId, status:
ok|skipped|failed, errorCategory}]}`. Errors: 400 invalid type or ID, 404 unknown, 409 archived or reserved project,
503 invalid guard.

## Skill extraction

**Request:** `POST /ai/extract-skills {type: employee|project, text, projectId?}`. `text` is required, at most 4,000
characters. `projectId` is allowed only for projects, so a project reserved for testing is refused before any
provider call.

**Response 200:** `{type, suggestions[{id, name, evidence, match: exact|alias|unknown, canonicalSkillId?, canonicalName?,
canonicalAliases[], possibleMatches[], kind?: required|preferred|unspecified}], warnings[{code, name, message}],
provider, model, promptVersion, sourceHash, usage?{inputTokens, outputTokens, cacheReadInputTokens?,
cacheCreationInputTokens?}, cost{status: estimated|unavailable|unknown, estimatedUsd?, pricingModel?, pricingSource?,
pricingAsOf?, note}, timing{totalMs, providerMs?}, providerRequestId?}`. `kind` is null for employees.
`possibleMatches` (unknown names only, at most 5) are hints, never equivalents. Nothing is saved.

**Errors** (ProblemDetails with `code`; `retryAfterSeconds`, `usage` and `cost` when known; provider text is never
returned):

| HTTP | `code` | Meaning |
|---|---|---|
| 400 | field errors | Invalid type, text or projectId |
| 409 | `heldOutProjectLocked` | Project reserved for testing |
| 503 | `heldOutGuardUnavailable` | Split file invalid: every project extraction refused |
| 503 | `extractionUnavailable` | No API key or model configured |
| 429 | `extractionBusy` | Another extraction is running |
| 429 | `extractionRateCapped` | Hourly limit reached (`retryAfterSeconds`) |
| 502 | `providerAuthFailed` | Provider 401/403 |
| 503 | `providerRateLimited` | Provider 429 |
| 502 | `providerUnavailable` | Provider 5xx/529 or unreachable |
| 502 | `providerRequestRejected` | Other provider 4xx |
| 502 | `providerUnexpectedResponse` | Redirect or unreadable response |
| 504 | `providerTimeout` | Request timeout or overall deadline |
| 502 | `modelMismatch`, `modelRefused`, `outputTruncated`, `invalidModelOutput` | Response discarded |
| 499 | — | The client cancelled; the provider call is cancelled |

`GET /ai/status` returns whether extraction is configured, the model, prompt version and limits.

## Evaluation results

- `GET /evaluations` returns `[{runId, kind: formal|reproduction|development, split, status: completed|failed,
  startedAt, finishedAt, implementationCommit, freezeCommit, manifestSha256, primaryProjects}]`, newest first, for
  valid run folders only.
- `GET /evaluations/{runId}` returns that run's `summary.json`. `runId` must match
  `yyyyMMddTHHmmssZ-{dev|test}-{kind}-{12 hex}`; anything else, or an invalid summary, returns 404.
- `GET /evaluations/extraction-smoke` returns the recorded skill-extraction smoke-test figures, or 404.
