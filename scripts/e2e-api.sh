#!/usr/bin/env bash
# Starts the isolated browser-test API (SM-07, D97). Normally launched by Playwright's webServer (src/frontend/playwright.config.ts),
# which also stops it. Never attaches to or stops another service.
#
#   bash scripts/e2e-api.sh            (expects skillmatch_e2e prepared by scripts/e2e-db-reset.sh --confirm-reset)
#
# - Release build into the gitignored .e2e/api folder (the owner's Debug output is not touched).
# - Database: exactly skillmatch_e2e on 127.0.0.1:5433; refuses a pre-set connection-string override.
# - Anthropic: every inherited Anthropic__* / ANTHROPIC_* variable is removed and the key is set to empty, and the environment is
#   E2E (no user-secrets), so extraction reports "not configured" and no provider request is possible. Browser tests mock extraction.
# - Port 5181 must be free; the script refuses to start otherwise.
set -euo pipefail

readonly PORT="5181"
readonly DB="skillmatch_e2e"
fail() { echo "refused: $*" >&2; exit 1; }

[[ -z "${ConnectionStrings__SkillMatch:-}" ]] || fail "ConnectionStrings__SkillMatch is set in the environment; unset it."
if lsof -nP -iTCP:"$PORT" -sTCP:LISTEN >/dev/null 2>&1; then fail "port ${PORT} is already in use; nothing was stopped."; fi

repo="$(git rev-parse --show-toplevel)"
password="$(grep -E '^POSTGRES_PASSWORD=' "$repo/.env" | head -1 | cut -d= -f2-)"
[[ -n "$password" ]] || fail "POSTGRES_PASSWORD is missing in .env."

out="$repo/.e2e/api"
dotnet build "$repo/src/backend/SkillMatch.Api/SkillMatch.Api.csproj" -c Release -o "$out" -v quiet -nologo >/dev/null

# Remove every inherited Anthropic setting, then set an explicitly empty key.
for name in $(env | cut -d= -f1 | grep -E '^(Anthropic__|ANTHROPIC_)' || true); do unset "$name"; done

cd "$out"
exec env \
  ASPNETCORE_ENVIRONMENT=E2E \
  DOTNET_ENVIRONMENT=E2E \
  Anthropic__ApiKey= \
  "ConnectionStrings__SkillMatch=Host=127.0.0.1;Port=5433;Database=${DB};Username=skillmatch;Password=${password}" \
  "Kestrel__Endpoints__Http__Url=http://127.0.0.1:${PORT}" \
  "Evaluation__ResultsRoot=${repo}" \
  "Matching__SplitFile=${repo}/data/evaluation/v1/split.json" \
  dotnet SkillMatch.Api.dll
