# Architecture

## Overview

The full application runs on one computer:

```
Browser ──> Vite + React (127.0.0.1:5173) ──/api proxy──> ASP.NET Core API (127.0.0.1:5080)
                                                             ├─> PostgreSQL 17 + pgvector, Docker (127.0.0.1:5433)
                                                             ├─> Ollama, EmbeddingGemma (127.0.0.1:11434)
                                                             └─> Claude API (HTTPS, only when "Extract skills" is selected)
CLI (migrate, seed, embed, evaluate) ──> same database and Ollama
```

The frontend and API run natively; Docker runs only the database. Every service binds to 127.0.0.1. No secret
reaches the browser.

The [online demo](DEPLOYMENT.md) runs the same API and frontend on AWS, entirely in containers. The frontend is built with
`VITE_DEMO_MODE=true`, which hides editing, and a proxy in front of the API refuses every request the demo doesn't need.

## Components

| Project | Responsibility |
|---|---|
| `src/frontend` | React, TypeScript, Vite and Material UI. Hand-written API types, a small fetch wrapper and TanStack Query. Pages load on demand. |
| `SkillMatch.Api` | Minimal API endpoints, validation, ProblemDetails errors, OpenAPI and health checks. |
| `SkillMatch.Core` | Domain logic with no external dependencies: validation, qualification rules (`eligibility-v1`), scoring (`scoring-v1`), embedding text templates, extraction rules and evaluation measures. |
| `SkillMatch.Infrastructure` | EF Core with Npgsql and pgvector, migrations, data services, seeding, the Ollama and Claude clients, health checks and the evaluation runner. |
| `SkillMatch.Cli` | Migrate, seed, embeddings, rating tools and the evaluation runner. Nothing destructive is reachable from the browser. |
| `tests/` | xUnit unit and integration tests; Vitest and Playwright tests live in `src/frontend`. |

## How the main features work

- **Traditional matching.** `MatchingService` applies the qualification rules, then scores each eligible employee from
  required skills, preferred skills and experience. Ties are broken by employee ID. No external calls are made.
- **AI-powered matching.** Employee and project texts are turned into 768-dimension vectors by EmbeddingGemma through
  Ollama, stored per record with a hash of the exact text, and compared with exact pgvector cosine distance. A vector
  is reused only while its text and model settings are unchanged.
- **Hybrid matching** combines the two scores (0.60 traditional, 0.40 AI-powered) on the same eligible employees. If
  any needed vector can't be prepared, hybrid falls back to traditional matching and says so.
- **Skill extraction.** `AnthropicGenerativeAiProvider` sends only the selected text to the Claude Messages API,
  validates the structured response and returns suggestions. Nothing is saved until the person accepts and saves.
- **Evaluation results** are saved files that the API serves read-only to the Evaluation page.

Details: [AI matching](AI_MATCHING_SPEC.md), [API](API_SPEC.md), [database](DATABASE_SCHEMA.md),
[evaluation](EVALUATION_RESULTS.md).

## Interfaces

- `IEmbeddingProvider`: embeds texts with a role and returns a vector or a failure for each input, plus the model
  identity. The Ollama implementation sends `truncate: false` and uses bounded batches.
- `IGenerativeAiProvider`: skill extraction. The model ID comes from configuration.
- Tests use clearly labeled fake providers.

## Data and startup

- EF Core migrations create the tables and the `vector` extension. Seeding is idempotent and uses stable IDs.
- Local secrets: the database password in the ignored `.env`; connection strings and the Claude key in .NET user-secrets.
  Committed configuration holds placeholders only.
- The health endpoint reports the database, Ollama and model identity, a cached embedding check made at startup, and
  whether Claude is configured. It never calls Claude.
- Matching requests can be cancelled. Embedding rows act as the cache; no other cache is needed at this scale.

## Technology versions

.NET 10 with EF Core and Npgsql 10.x and Pgvector.EntityFrameworkCore; Node.js 24; React 19, Vite and Material UI;
PostgreSQL 17 with pgvector (image pinned by digest); xUnit v3 on Microsoft.Testing.Platform; Vitest and Playwright.
Versions are pinned in `global.json`, `Directory.Packages.props` and `package-lock.json`.

The interface bundles the Manrope and Inter variable fonts (`@fontsource-variable/manrope` 5.3.2 and
`@fontsource-variable/inter` 5.3.1), served by the application itself. Both are licensed under the SIL Open Font
License 1.1; the license texts and copyright notices are in each package's `LICENSE` file under
`src/frontend/node_modules/@fontsource-variable/`. Include them if the built frontend (`src/frontend/dist`) is
redistributed.
