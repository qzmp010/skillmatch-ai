# Decisions

Design decisions by ID. IDs are stable because code comments and other documents refer to them. Later decisions that
change earlier ones say so.

## Scope and foundation

| ID | Decision | Notes |
|---|---|---|
| D01 | A self-contained matching application whose design could be reused later. | No marketplace features. |
| D02 | React/TypeScript, ASP.NET Core, PostgreSQL with pgvector, Claude API. | |
| D03 | Runs locally on one Mac; no cloud deployment. | Replaced cloud deployment in the original plan. Still applies to the full application; D101 adds an online demo. |
| D04 | Superseded. | No longer applies. |
| D05 | .NET 10 LTS, Node 24 LTS, Vite and Material UI, EF Core, PostgreSQL 17 in Docker, Ollama EmbeddingGemma. | Confirmed; Node 24 kept (D16). |
| D06 | Single user, loopback only, no login. | Confirmed by D24. |
| D07 | Traditional weights 0.45 required / 0.40 preferred / 0.15 experience; hybrid 0.60 traditional / 0.40 AI-powered; same qualification checks. | Fixed as `scoring-v1` (D13, D17). |
| D08 | Individual employee-for-project matching on fictional data: skills catalog with aliases, optional proficiency and skill years, optional availability requirement, AI extraction for employees and projects. | No real assignments. |
| D09 | 80 employees and 15 projects; 5 development and 10 test projects; manually reviewed ratings. | Confirmed by D24. |
| D10 | Audit the repository, machine and installed tools before building. | Resolved: macOS arm64, required ports free, no Claude key configured at the start. |
| D11 | Verify the model digest, vector size and package versions before use. | Resolved: `embeddinggemma:latest` `sha256:85462619…79f1`, 768 dimensions, 2,048-token context; packages pinned (D30). |
| D12 | The local evaluation takes the place of cloud deployment evidence. | The evaluation ran locally. The online demo came later (D101). |
| D13 | `scoring-v1` fixed: B = 0.45R + 0.40P + 0.15E, H = w·B + (1 − w)·S, S = (c + 1)/2. Because R = 1 for every eligible employee, the effective hybrid weights are 0.24·P + 0.09·E + 0.40·S plus a constant 0.27. | Documented in AI_MATCHING_SPEC and the evaluation. With a positive minimum, E = 1 for every eligible employee. |
| D14 | Ties are broken by employee UUID; results are also reported adjusted for equal scores, with ties that cross rank 5 listed. | Otherwise hybrid could gain only by breaking arbitrary ties. |
| D15 | Ratings and evaluation results are versioned files (`data/evaluation/`, `artifacts/evaluation/<run-id>/`), not database tables. | Reviewable in Git; one source of truth. |
| D16 | Keep Node.js 24 LTS and choose frontend packages that support it. | Rejected moving to Node 26. A zsh login shell on the development Mac resolves Node 26, so frontend commands run where Node 24 resolves. |
| D17 | Hybrid weight fixed at 0.60 with no tuning; any weight exploration only on development projects. | Prevents tuning on test projects. |
| D18 | EmbeddingGemma with `truncate: false`, query and document roles, template `tmpl-v1`, text limits, bounded batches, vector validation; hybrid falls back entirely to traditional if any vector is missing, and the evaluation fails instead. | See AI_MATCHING_SPEC, "Embedding lifecycle". |
| D19 | Test Pgvector.EntityFrameworkCore on EF Core 10.x first; keep parameterized Npgsql SQL as a fallback. | The test passed; both paths stay covered by tests. |
| D20 | The Claude client and model are set in backend configuration. Live API requests may incur charges; automated tests use simulated responses. | |
| D21 | The database password is in an ignored `.env` (only `.env.example` committed); connection strings and the Claude key are in .NET user-secrets; committed settings hold placeholders. | Implemented. |
| D22 | The fictional dataset and the initial suitability ratings and explanations were drafted using AI before matching was performed. All ratings were subsequently reviewed by the owner, without seeing rankings. A separate sample of ineligible employees is rated, and everything is fixed before the test projects are ranked. | See EVALUATION_PLAN. |
| D23 | Apply the initial specification corrections (C01–C19). | Documentation only. |
| D24 | Confirmed: local only without login, 80 employees and 15 projects, 5 development and 10 test projects, no cloud deployment, optional features deferred. | Resolves D06 and D09. D101 later added a read-only online demo. |
| D25 | Superseded. | No longer applies. |
| D26 | No separate `/matches/explain` endpoint; the rule-based explanation is part of every match result. | An AI-written explanation remains a possible addition (FR-16). |

## Tooling and data management

| ID | Decision | Notes |
|---|---|---|
| D27 | Backend tests use xUnit v3 on Microsoft.Testing.Platform (enabled in `global.json`); filters use `dotnet test ... -- --filter-trait`. | Rejected: downgrading to xUnit v2 on VSTest. |
| D28 | The CLI project was created when seeding first needed it; until then migrations used the pinned `dotnet ef` tool. | |
| D29 | Playwright added with the browser smoke tests; earlier frontend tests use Vitest. | |
| D30 | Keep the pinned dependency versions and the pgvector regression tests; re-run them after any EF Core, Npgsql or pgvector change. | Version changes need approval. |
| D31 | The project with no eligible employees is a development project (`prj-dev-05`); every test project has eligible employees. | |
| D32 | `eligibility-v1` is pure domain logic. A `minimumYears` of null or 0 sets no experience requirement, so unknown years pass; a positive minimum needs known years at or above it. A project without required skills passes only the skill check. | Scoring unchanged. |
| D33 | Rating rows keep Claude's `proposedGrade` and add `reviewerNotes`; `grade` stays empty until the owner reviews. | Allows an AI-vs-owner comparison. |
| D34 | Ratings cover every eligible employee of the 10 test projects plus up to 5 sampled ineligible employees per project (seed `sm02-v1`); development projects aren't rated. | 98 + 50 = 148 rows. |
| D35 | The owner's review is blind by default: the export shows no proposals, reasons, scores or positions. Imports validate the whole file and write atomically. `labels.json` is the single source of truth. | Avoids anchoring on AI proposals. |
| D36 | Seeding never overwrites local edits; `dataset verify-db` compares the database with the dataset. The evaluation must use verified, unmodified data. | |
| D37 | Skill catalog changes take a PostgreSQL advisory lock; unique indexes are the backstop and collisions return 409. | Verified by a concurrency test. |
| D38 | Deferred: an alias management screen, unarchiving, optimistic concurrency and secondary interface features. | |
| D39 | The dataset is curated, versioned JSON with deterministic UUIDs; its SHA-256 identifies the version. | |
| D40 | Employees is the home page; `/` redirects there. | |
| D41 | Updating an archived record returns 409; archiving returns 204 and is idempotent. | No unarchive (D38). |
| D42 | A duplicate skill name or alias returns 409 with `existingSkillId`, and the interface selects the existing skill. | Backed by D37. |
| D43 | snake_case database names come from a small convention in `SkillMatchDbContext`. | Rejected: an extra naming package. |
| D44 | Directory search may match aliases and partial skill names (`q=js` finds Node.js, never Java), but this never affects the exact required-skill check. | |
| D45 | The short texts in the fictional dataset are accepted as a characteristic and disclosed. | May favor traditional matching. |
| D46 | Bundle optimization, Playwright and responsive checks deferred to release stabilization. | Done in D96 and D97. |
| D47 | The evaluation needs an isolated, verified database, because the application database changes with normal use. | Implemented in D87. |
| D48 | Malformed or wrongly typed JSON returns 400 in every environment; unexpected server failures still return 500 without details. | Covered by regression tests. |

## Traditional matching

| ID | Decision | Notes |
|---|---|---|
| D49 | Projects listed under `test` in `data/evaluation/v1/split.json` are locked for matching (409 `heldOutProjectLocked`), always on, checked before any data is loaded. A missing or invalid split file refuses all matching (503). The path resolves from the repository root. | Protects the blind review and the evaluation. The evaluation runner verifies the fixed settings itself. |
| D50 | Ranking uses an exact integer comparison key, `20·nR·nP·T·B = 9·r·nP·T + 8·p·nR·T + 3·min(Y,T)·nR·nP`, so equal scores always tie; UUID order is the ordinal order of the lowercase text. | Rejected: floating-point comparison. |
| D51 | Unimplemented strategies returned 501. | Superseded. |
| D52 | `GET /api/matches/options` reports versions, strategies and locked projects. | |
| D53 | Match responses include exclusion counts, configuration, timing and score components. | |
| D54 | Minor implementation choices, including loading the split file at startup. | |
| D55 | Compare matches lists every non-archived project; locked ones are disabled. | |

## AI-powered and hybrid matching

| ID | Decision | Notes |
|---|---|---|
| D56 | Template `tmpl-v1` with document and query roles; names, department, availability, years, certifications, proficiency and the project name are excluded. | Roles from the EmbeddingGemma model card. Any change needs a new template version. |
| D57 | Compare returns traditional, hybrid and AI-powered columns from one snapshot; if embeddings fail, the traditional column stays valid and the others are marked unavailable. | Traditional results are never shown as hybrid. |
| D58 | A failed AI-powered-only request returns 503 `semanticUnavailable`. | |
| D59 | Each result carries its real ranks in every approach; rank changes are shown only against the displayed traditional list. | No rank is invented. |
| D60 | Weight overrides are rejected with 400; the hybrid weight is fixed at 0.60. | |
| D61 | Embeddings are refreshed outside a transaction and re-verified in a fresh snapshot before ranking; a concurrent edit makes a vector outdated, never used. | See AI_MATCHING_SPEC. |
| D62 | Tests confirm traditional matching makes no embedding calls. | |
| D63 | `POST /api/embeddings/refresh` and `embed --stale` / `embed --status`; projects reserved for testing are never embedded by the application. | The evaluation runner has its own verified path (D86). |
| D64 | Batch size 16, timeout 30 seconds; the model identity is checked before generating and before accepting results. | |
| D65 | Source-change behavior is tested with isolated fixtures. | |
| D66 | Start the existing database container; no reset or volume deletion. | The container had been removed and was recreated on the existing volume, with data intact. |
| D67 | Hybrid ordering uses an exact rational comparison of H; pgvector distances are deterministic on the same hardware and software. | |
| D68 | The database container may be recreated on the existing `skillmatch_pgdata` volume. | The volume (created 2026-12-08 08:03 UTC) was intact each time; no reset. |
| D69 | Minor test adjustments. | |
| D70 | Every AI-powered, hybrid or compare request with eligible employees checks the model identity, including requests that use only cached vectors. If the check fails, cached vectors aren't used. | Fixed a gap found in review. |
| D71 | The evaluation needs a dedicated CLI path for the test projects; the application stays locked. | Implemented in D86. |
| D72 | Keep pinned dependencies and the fixed scoring, model, template and weight. | |

## Claude skill extraction

| ID | Decision | Notes |
|---|---|---|
| D73 | A small typed `HttpClient` provider (no SDK): one POST to the fixed Messages endpoint per attempt, no redirects or cookies, redacted headers, bounded response size, `anthropic-version: 2026-10-21`. | Extraction only. |
| D74 | Model `claude-haiku-5-5`, effort `low`, `max_tokens` 4,096, set in backend configuration only. The response model must match; refusals, truncation and unexpected output are distinct errors. | No model fallback. |
| D75 | No automatic retries of any kind; the person can retry. | |
| D76 | Only the experience text or project description is sent (at most 4,000 characters), as a JSON string with a fixed prompt `extract-v1` and a closed output schema. | |
| D77 | Strict response parsing, then per-suggestion checks: limits, the evidence rule, sensitive and non-skill names, exact name-or-alias lookup, the mention rule, and negation, learning and instruction wording. | Conservative filters, not guarantees; people confirm every suggestion. |
| D78 | One extraction at a time and at most 20 requests per rolling hour per API process (in memory); timeouts 45 seconds per attempt and 60 overall. Cost estimates use reported tokens and the dated Haiku 5.5 price ($0.10/$0.50 per million tokens, as of 2026-12-08); unknown usage is reported as unknown, never zero. | Not an account spending cap. |
| D79 | Projects reserved for testing are refused before any provider call (409); an invalid split refuses all project extraction (503). Demonstrations use separate fictional text. | |
| D80 | Each suggestion is accepted, changed or rejected individually; only Save stores it, and existing rows are never replaced. A different skill is accepted as AI-confirmed only if the quote names it. Editing the text makes pending suggestions outdated. Creating a catalog skill for an unknown suggestion is a separate, confirmed action. | Amended by D84. |
| D81 | The extraction response keeps the specified fields and adds match details, usage, cost and timing; errors are ProblemDetails with a sanitized `code`. | |
| D82 | Implementation details: AI-confirmed skills need evidence; `GET /api/ai/status` reports configuration without a provider call; unsupported project kind hints become `unspecified`; Claude counts as configured only with a key and a model; a cancelled request returns 499. | |
| D83 | On every employee save, each AI-confirmed skill's evidence must appear in the current experience text and name the skill; otherwise remove it, re-extract or make it manual. | A consistency check, not proof of origin. |
| D84 | Project suggestions preselect Required or Preferred when the validated kind says so; `unspecified` needs a choice, and Accept is the confirmation. | Frontend only; amends D80. |
| D85 | Scripts and test cleanup stop only the processes and containers they started; existing services are never stopped unconditionally. | Followed an incident in which a test cleanup stopped a database in use. |

## Evaluation

| ID | Decision | Notes |
|---|---|---|
| D86 | Only the evaluation runner can rank test projects, after full verification and explicit confirmation. Measures are `metrics-v1`; undefined values are never treated as zero. | See the evaluation technical reference. |
| D87 | Separate evaluation database `skillmatch_eval`, with a connection derived from the existing one and a guard on host, port, exact name and `current_database()`. Strict verification requires exactly the canonical data and never repairs. | The application and ordinary CLI commands refuse it. |
| D88 | Two-commit freeze: the manifest was committed alone (F) on top of the implementation (C), and the run verified both commits, a clean tree, the build and every recorded hash. | |
| D89 | Results are written once to `artifacts/evaluation/<run-id>/` and served read-only. | |
| D90 | Timing: 5 warm repetitions per project in alternating order; ranking cost reported as a $0 provider fee; the extraction smoke-test cost reported separately. No weight sweep. | |
| D91 | `data/evaluation/README.md` corrected to say the ratings were reviewed. | Documentation only. |
| D92 | The final run used a clean Release build of the exact commit (`scripts/evaluation-clean-run.sh`, kept in the original history archive). | |
| D93 | The single final run `20261210T072239Z-test-formal-b9dc24b59e98` is the evaluation result, run from implementation commit C `328bbe5` and freeze commit F `b9dc24b` (original commits, kept in the private history archive). Its five files stay unchanged; additional records are kept separately in `artifacts/evaluation/provenance/`. Any further run must leave the original unchanged. | Rejected: changing the manifest or results afterwards. |
| D94 | The Evaluation page is a plain-language dashboard (suitable recommendations, suitable employees found, ranking quality) with strategy colors slate, indigo and teal; technical details stay in the evaluation document. All numbers come from the results file. | |
| D95 | The evaluation is complete. An early report's "8 of 10" was corrected to the verified 7 of 10. | Only the interpretation changed. |

## Release and presentation

| ID | Decision | Notes |
|---|---|---|
| D96 | Shared footer notice, sentence-case navigation, plain-language System status, a not-found page, route-level code splitting and narrow-width fixes. | |
| D97 | Browser tests run on a separate `skillmatch_e2e` database with their own servers and no paid calls. | |
| D98 | Fresh-setup check on an isolated Compose project; pattern-based security scans. | |
| D99 | Remove calendar dates without a functional or evidentiary purpose. | |
| D100 | Forest & ivory visual design with Manrope and Inter, sentence-case buttons and AA-contrast status colors. | |

## Online demo

| ID | Decision | Notes |
|---|---|---|
| D101 | Publish a read-only online demo on AWS. The full application stays local and without login. | Amends D03, D12 and D24. Editing and skill extraction are unavailable online. |
| D102 | One `t4g.small` server running Docker Compose, reached only through a CloudFront VPC origin, with no public IPv4 address. | Avoids the cost of a load balancer, NAT gateway and managed database. No redundancy. |
| D103 | Two independent barriers against public embedding generation: a gateway that refuses embedding requests while the site is open, and a database login that can't write. | All vectors are prepared while the site is closed. |
| D104 | Save employee vectors one at a time during installation. | At the server's baseline CPU speed, a bulk refresh reached its time limit before saving anything. |
