# Security

## Data

- Only fictional profiles and projects; no real personnel records or sensitive personal attributes.
- Every page shows the footer notice "SkillMatch AI — Demonstration using fictional employee and project data."

## Local application

- Single user, no login. Every service binds to 127.0.0.1: the database is published as `127.0.0.1:5433:5432`
  (Docker Desktop would otherwise publish on all interfaces), the API on `http://127.0.0.1:5080`, and Vite with
  `host: '127.0.0.1'` and `strictPort`.
- Don't use tunnels, LAN exposure or `--host 0.0.0.0`. The full application has no login, so making it public would first
  need authentication and a new security review.

## Online demo

The public demo is a separate, read-only deployment. It accepts only browsing and matching requests, can't generate
embeddings or change application data, limits how often each visitor can call it, and has no Claude API key.
[Deployment](DEPLOYMENT.md#security) describes the safeguards.

## Secrets

These apply to the local application. The demo server creates its own random database passwords, readable only by its
administrator.

- The database password is in the ignored `.env`; only `.env.example` is committed.
- Connection strings and the Claude key `Anthropic:ApiKey` are in .NET user-secrets (development only, unencrypted).
  The application never reads `ANTHROPIC_API_KEY`.
- Secrets never appear in source, the browser, logs, prompts or screenshots. Check the key's presence with the
  health endpoint, not `dotnet user-secrets list`. Rotate a leaked key immediately.

## Claude skill extraction

- Claude is called only when a person selects **Extract skills**; health checks never call it.
- Only the selected text is sent (employee experience or project description), with no names or IDs. Prompts,
  texts and responses are not stored or logged.
- The key is sent only as a header to the fixed endpoint `https://api.anthropic.com/v1/messages`; redirects and
  cookies are disabled and request headers are redacted in logs.
- One request at a time, at most 20 per hour per API process, no automatic retries. These limits reset when the API
  restarts and aren't an account spending cap; set one in the Anthropic Console.
- The text is treated as data, not instructions. Responses must match a closed schema and pass deterministic checks,
  and are displayed as plain text. This reduces but can't eliminate prompt-injection risk, so a person confirms
  every suggestion.
- Saved AI-confirmed skills must keep evidence that appears in the experience text and names the skill. This is a
  consistency check, not proof that Claude produced the text.

## Input and data handling

- Requests are validated, text over the limit is rejected (never truncated), and EF Core parameters are used. There is
  no arbitrary SQL and no AI tool execution.
- Archive instead of delete. Never run `docker compose down -v` or drop or reset a database without explicit
  confirmation.
- Integration tests run only on `skillmatch_test`; the fixture checks the host, port and exact name first. Browser
  tests use their own `skillmatch_e2e` database through a guarded reset script.

## Protecting the evaluation

- The application can't match the 10 test projects or extract skills for them; if `data/evaluation/v1/split.json` is
  invalid, all matching is refused.
- Only the command-line evaluation runner could rank test projects, on its own `skillmatch_eval` database. Results are
  read-only in the API. Details: [evaluation technical reference](EVALUATION_PLAN.md).

## Dependencies and repository

- Lockfiles and pinned versions; review advisories before upgrading.
- Review every Git change before committing. Don't paste credentials into AI chats.
