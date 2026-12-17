# Test plan

## Commands

```fish
# Backend: unit and integration tests (the database container must be running)
dotnet test --solution SkillMatch.slnx
dotnet test --project tests/SkillMatch.UnitTests                                            # unit only
dotnet test --project tests/SkillMatch.IntegrationTests -- --filter-not-trait "live=ollama"  # without Ollama

# Frontend: typecheck, lint, unit and component tests, production build
cd src/frontend; npm run typecheck; npm run lint; npm test; npm run build

# Browser tests: prepare the separate database, then run (from the repository root)
bash scripts/e2e-db-reset.sh --confirm-reset
cd src/frontend; npm run e2e
```

For a full backend check, use a Release build so a running development API is unaffected:
`dotnet build SkillMatch.slnx -c Release --no-incremental`, then
`dotnet test --solution SkillMatch.slnx -c Release --no-build < /dev/null`.

## Latest results

| Suite | Result | When |
|---|---|---|
| Backend (xUnit, Release, including 3 live-Ollama tests) | 456 passed, 0 failed, 0 skipped; build with 0 warnings | Before the online demo was deployed |
| Frontend (Vitest) | 109 passed, including 14 for demo mode; typecheck, lint, and the normal and demo builds pass | Before the online demo was deployed |
| Browser (Playwright) | 17 passed | Before the online demo was deployed |

## What is tested

**Backend** (xUnit v3 on Microsoft.Testing.Platform):

- **Data management:** create, edit, read and archive on real PostgreSQL; required fields; duplicate aliases;
  invalid references, dates and experience; over-long text rejected (400, never truncated); archived records excluded.
- **Required qualifications:** missing required skills, unknown or insufficient experience, availability, empty
  requirements, archived records; all approaches use the same eligible employees.
- **Scoring:** hand-calculated `scoring-v1` examples, ties broken by employee ID, bounds, effective weights, and no
  external calls in traditional matching (fake providers assert zero calls).
- **Vector search:** the real pgvector extension and cosine ordering; a live Ollama smoke test (768 dimensions,
  pinned digest); over-long input fails instead of being truncated; outdated-vector detection; rejection of invalid
  vectors; batch failures isolated to one record.
- **Hybrid matching:** fixed weight, same qualification checks, full fallback with a truthful status, AI-powered-only
  503.
- **Health:** ordinary polling makes no embedding request and no Claude call.
- **Claude extraction:** fake providers and scripted HTTP responses only (no live calls in tests): schema
  validation, evidence and mention rules, duplicates, a prompt-injection example, error mapping, limits, and that
  nothing unconfirmed is saved.
- **Evaluation:** hand-calculated measures and tie examples (`RankingMetricsTests`); runner and API tests on an
  independent fixture dataset with a test-only fake embedding provider. No canonical test project is ranked by any
  test.
- **Projects reserved for testing:** locked for matching, refresh and extraction, and fail-closed when the split file
  is invalid.

**Frontend** (Vitest and Testing Library): forms, validation and character limits; the extraction review flow
(accept, change, reject, outdated suggestions, nothing saved before Save); Compare matches, including fallback, locked
projects and the AI-powered column; the Evaluation dashboard checked against the committed results file; System
status states; demo mode, which hides editing; navigation, footer and not-found page; theme colors, fonts and contrast floors.

**Browser** (Playwright 1.65.2, installed Chrome; `PW_CHANNEL=chromium` uses Playwright's Chromium):

- shell and health, navigation, footer on every page, keyboard navigation, not found;
- employees: search, profile, create, edit, archive; projects: requirements, create with manual and mocked AI
  suggestions (nothing written before Save), edit, archive;
- Compare matches: traditional and hybrid results that all hold the required skills; projects reserved for testing
  locked in the interface and the API;
- Evaluation: headline values, the three approaches, the project list and selector, read-only;
- responsive layout: 9 pages at 1280, 820 and 390 px with no horizontal overflow and a correctly placed footer
  (screenshots in the gitignored `src/frontend/test-results/`);
- fonts drawn from the bundled web fonts, no requests to other origins, theme colors and focus outlines.

## Test isolation

- **Integration tests** use only `skillmatch_test`. Before any cleanup, the fixture checks that the host is loopback,
  the port is 5433 and the name is exactly `skillmatch_test`; otherwise it refuses to run.
- **Browser tests** use the disposable `skillmatch_e2e`. `scripts/e2e-db-reset.sh` requires `--confirm-reset`,
  refuses any other or protected database name and a pre-set `ConnectionStrings__SkillMatch`, and checks that the
  container is the project's database on 127.0.0.1:5433 before dropping and recreating it. It then migrates, seeds,
  creates employee and development-project embeddings, and verifies the data.
- Playwright starts its own API (`scripts/e2e-api.sh`, 127.0.0.1:5181) and Vite server (`vite.e2e.config.ts`,
  127.0.0.1:5175), refuses occupied ports and stops both afterwards. It never uses 5080 or 5173.
- **No paid calls:** the test API removes every Anthropic setting and runs with an empty key; extraction is mocked in
  the browser and any request to `anthropic.com` is blocked.
- Tests run one at a time and archive the temporary records they create; the next reset removes them.

## Release checks

These checks were run once, before release:

- **Fresh setup:** a copy of the source on an isolated Compose project (`scripts/fresh-setup.compose.yaml`) was built,
  migrated, seeded and started; data survived API and database restarts. A clone of the committed source was also
  installed, typechecked and built.
- **Production build:** the built frontend was checked on 10 page states at three widths: all requests local, every
  page loading.
- **Security:** only loopback listeners; `.env` never committed; pattern scans of the Git history for keys, tokens and
  passwords (not a dedicated secret scanner).
- **Accessibility:** automated contrast and keyboard-focus checks, not a full WCAG audit.
- **Live skill extraction:** three live Claude requests (an employee text, a project text and a prompt-injection
  example) all succeeded with correct evidence and catalog matches; an earlier attempt was rate-limited. Estimated cost
  $0.000680.
- **Manual acceptance:** a final browser checklist of 19 items passed.

## Online demo checks

These checks used the release images, first on a local 2 GiB virtual machine and then on AWS:

- **Local:** installation at full speed and at 40% of one CPU core, interrupted and repeated installations, failure of each
  container, reboots, update, rollback, backup and restoration.
- **Local endurance:** 1 hour 42 minutes of light traffic, with no errors across 1,164 requests. A planned 12-hour run was
  shortened, so longer-term reliability is untested.
- **On AWS:** all 37 public request checks (`deploy/smoke.sh`), rate limits with forged visitor addresses, write attempts
  with the read-only login, container access to server credentials, browser checks on desktop and mobile widths, and
  recovery after a reboot. All passed.
- **Same results:** on AWS, all 85 vectors and the results for the five development projects, in all four matching modes,
  were identical to a local run of the same code.

[Deployment](DEPLOYMENT.md#performance) lists the measured performance.

Tests that use fake providers are labeled as such; they don't count as live integration.
