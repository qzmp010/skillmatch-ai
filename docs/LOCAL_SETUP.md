# Local setup

The [README](../README.md) has the quick start. This guide covers installation details, configuration, the
command-line tool and troubleshooting. Commands use the fish shell and run from the repository root. The online demo is
set up separately; see [deployment](DEPLOYMENT.md).

## Prerequisites

| Tool | Notes |
|---|---|
| .NET SDK 10 | Version pinned by `global.json` (10.0.404 or later) |
| Node.js 24 | Required; `src/frontend/.npmrc` makes `npm ci` fail on another major version |
| Docker Desktop | Runs only the database |
| Ollama | Runs the embedding model locally |

Check them in the shell you will use:

```fish
node -v                  # must print v24.x
dotnet --version
docker compose version
ollama pull embeddinggemma
curl -s http://127.0.0.1:11434/api/tags    # embeddinggemma:latest should be listed
```

If several Node versions are installed and `node -v` is not 24, put Node 24 first, for example
`fish_add_path -m /opt/homebrew/opt/node@24/bin`.

The application expects the model digest
`sha256:85462619ee721b466c5927d109d4cb765861907d5417b9109caebc4e614679f1` (768 dimensions). If the installed model
is a different version, AI-powered and hybrid matching report "unavailable" and traditional matching keeps working.

## Services and ports

| Service | Address |
|---|---|
| Frontend (Vite) | http://127.0.0.1:5173 |
| API (ASP.NET Core) | http://127.0.0.1:5080 |
| PostgreSQL 17 + pgvector (Docker) | 127.0.0.1:5433 |
| Ollama | http://127.0.0.1:11434 |

Nothing binds to `0.0.0.0`. Don't use `--host 0.0.0.0`, tunnels or LAN exposure; the application has no login.

## Databases

`docker compose up -d db` starts one PostgreSQL container on the `skillmatch_pgdata` volume. Its first start creates:

| Database | Used by |
|---|---|
| `skillmatch` | The application |
| `skillmatch_test` | Integration tests (guarded: loopback, port 5433 and this exact name) |
| `skillmatch_eval` | The evaluation runner only (see the [evaluation technical reference](EVALUATION_PLAN.md)) |

The browser tests create their own `skillmatch_e2e` database ([test plan](TEST_PLAN.md)).

`psql` isn't needed locally; use `docker compose exec db psql -U skillmatch -d skillmatch`. Stop the database with
`docker compose stop`. **Never run `docker compose down -v`**: it deletes the volume and all data.

## Configuration and secrets

- **Database password:** the ignored `.env` file (`POSTGRES_PASSWORD`). Only `.env.example` is committed.
- **Connection strings** `ConnectionStrings:SkillMatch` and `ConnectionStrings:SkillMatchTest`: .NET user-secrets of
  the API project. The integration tests use the same user-secrets.
- **Claude API key** `Anthropic:ApiKey` (optional): user-secrets only. The application never reads
  `ANTHROPIC_API_KEY`. Create a dedicated key in the Anthropic Console and
  set a spend limit there.

User-secrets are stored unencrypted in your user profile, for development only. Don't run `dotnet user-secrets list`
where the output could be recorded. To check the Claude key, use the health endpoint instead
(`curl -s http://127.0.0.1:5080/api/health`, field `claude.configured`). To remove it:
`dotnet user-secrets remove "Anthropic:ApiKey" --project src/backend/SkillMatch.Api`.

Claude settings in `appsettings.json`: model `claude-haiku-5-5`, one extraction at a time, at most 20 requests per
hour per API process, 4,000 characters per request, no automatic retries. The interface shows token usage and an
estimated cost; actual charges are in the Anthropic Console.

### A second copy on the same computer

A second checkout is not isolated by default. `compose.yaml` fixes the Compose project name (`skillmatch-ai`) and
volume name (`skillmatch_pgdata`), so `docker compose up` in another checkout attaches to the existing database.
User-secrets are keyed by the project's `UserSecretsId`, not by folder, so `dotnet user-secrets set` in another
checkout overwrites the existing connection strings and key.

To run a second copy, use a Compose override with its own project name, port and volume, as
`scripts/fresh-setup.compose.yaml` does:

```fish
docker compose -p skillmatch-fresh -f compose.yaml -f scripts/fresh-setup.compose.yaml config   # inspect first
docker compose -p skillmatch-fresh -f compose.yaml -f scripts/fresh-setup.compose.yaml up -d db
```

Then pass connection strings as environment variables (`ConnectionStrings__SkillMatch=...`) instead of user-secrets.

## Demo data

```fish
dotnet run --project src/backend/SkillMatch.Cli -- dataset validate
dotnet run --project src/backend/SkillMatch.Cli -- seed --dry-run
dotnet run --project src/backend/SkillMatch.Cli -- seed
dotnet run --project src/backend/SkillMatch.Cli -- dataset verify-db
```

`seed` loads the fictional dataset (`data/synthetic/v1/`: 80 employees, 15 projects). It's safe to re-run: it adds
missing records, leaves identical ones alone and skips, without overwriting, records you have edited or archived.
`dataset verify-db` reports whether the database still equals the original dataset.

AI-powered matching creates embeddings on first use and reuses them until the text changes. To prepare them all in
advance: `dotnet run --project src/backend/SkillMatch.Cli -- embed --stale`.

## Command-line tool

`dotnet run --project src/backend/SkillMatch.Cli -- help` lists every command. None of them deletes or overwrites data.

| Command | Effect |
|---|---|
| `migrate` | Apply database migrations |
| `seed [--dry-run]` | Load the demo dataset |
| `dataset validate` / `dataset verify-db` | Check the dataset files / compare the database with them |
| `embed --status` / `embed --stale` | Count embeddings / create missing or outdated ones (projects reserved for testing are skipped) |
| `labels validate` | Check the suitability ratings file |

The rating-review and evaluation commands are described in the [evaluation technical reference](EVALUATION_PLAN.md).

## Adding a database migration

```fish
dotnet build SkillMatch.slnx
dotnet ef migrations add <Name> --no-build --project src/backend/SkillMatch.Infrastructure --startup-project src/backend/SkillMatch.Api --output-dir Persistence/Migrations
```

Migrations must be additive. `dotnet run --project src/backend/SkillMatch.Cli -- migrate` applies them.

## Useful checks

```fish
curl -s http://127.0.0.1:5080/api/health      # database, Ollama, model and Claude configuration
curl -s -X POST http://127.0.0.1:5080/api/health/embedding-verification   # re-check the embedding model
```

The API's OpenAPI document is at http://127.0.0.1:5080/openapi/v1.json.

## Maintenance

- Dependencies use pinned versions. After upgrading, rerun the relevant regression tests.
- Add tests for new functionality and preserve existing checks. Simulated AI providers are for testing only.
- Preserve saved evaluation records: the files listed in `data/evaluation/v1/freeze-manifest.json`, the manifest
  itself and the results in `artifacts/evaluation/`. Changes to matching rules, scoring weights, embedding models or
  suitability ratings require a new evaluation version.
- Scripts and tests should stop only the services they start.

## Troubleshooting

- **`ConnectionStrings:SkillMatch is not configured`:** set the connection strings (README, "Getting started").
- **Port already in use:** Vite and the API use fixed ports. Stop the other process rather than changing ports.
- **`skillmatch_test` or `skillmatch_eval` missing:** they are created only when the volume is first initialized.
  Create them manually, for example
  `docker compose exec db psql -U skillmatch -d skillmatch -c 'CREATE DATABASE skillmatch_test OWNER skillmatch;'`.
- **AI-powered matching unavailable:** check that Ollama is running and the model digest matches (System status).
- **`dotnet test` seems to hang in a script or non-interactive shell:** redirect input, for example
  `dotnet test --solution SkillMatch.slnx < /dev/null`. Interactive terminals are not affected.
