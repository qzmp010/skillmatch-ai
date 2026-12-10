#!/usr/bin/env bash
# Guarded reset of the disposable browser-test database skillmatch_e2e (SM-07, D97).
#
#   bash scripts/e2e-db-reset.sh --confirm-reset
#
# Drops and recreates exactly one database, skillmatch_e2e, on the project's loopback PostgreSQL (127.0.0.1:5433), then
# migrates it, seeds the canonical synthetic-v1 dataset and prepares employee and development-project vectors with local Ollama.
# Held-out project vectors are never generated (the CLI refuses them by design). No other database is touched.
#
# Fail-closed checks before the DROP:
#   - explicit --confirm-reset; no connection-string override in the environment;
#   - the target name is the literal skillmatch_e2e and not a protected name;
#   - exactly one running container publishes 127.0.0.1:5433, it is this project's db service, and no other address publishes it;
#   - the server reports port 5432 inside that container, and the target database is not the one the admin session uses.
# The password is read from .env inside this script and never printed.
set -euo pipefail

readonly TARGET_DB="skillmatch_e2e"
readonly HOST="127.0.0.1"
readonly PORT="5433"
readonly PROTECTED=("skillmatch" "skillmatch_eval" "skillmatch_test" "postgres" "template0" "template1")

fail() { echo "refused: $*" >&2; exit 1; }

[[ "${1:-}" == "--confirm-reset" && $# -eq 1 ]] || fail "run with exactly --confirm-reset (this drops and recreates ${TARGET_DB})."
[[ -z "${ConnectionStrings__SkillMatch:-}" ]] || fail "ConnectionStrings__SkillMatch is set in the environment; unset it (the script builds its own)."
[[ "$TARGET_DB" == "skillmatch_e2e" ]] || fail "unexpected target database name."
for p in "${PROTECTED[@]}"; do [[ "$TARGET_DB" != "$p" ]] || fail "target is a protected database."; done

repo="$(git rev-parse --show-toplevel)"
[[ -f "$repo/.env" ]] || fail ".env not found (copy .env.example and set POSTGRES_PASSWORD)."
password="$(grep -E '^POSTGRES_PASSWORD=' "$repo/.env" | head -1 | cut -d= -f2-)"
[[ -n "$password" ]] || fail "POSTGRES_PASSWORD is empty in .env."

# Identify the one container publishing the expected loopback port.
containers="$(docker ps --filter "publish=${PORT}" --format '{{.ID}}')"
[[ -n "$containers" && "$(printf '%s\n' "$containers" | wc -l | tr -d ' ')" == "1" ]] || fail "expected exactly one running container publishing ${PORT}."
cid="$containers"
service="$(docker inspect -f '{{ index .Config.Labels "com.docker.compose.service" }}' "$cid")"
project="$(docker inspect -f '{{ index .Config.Labels "com.docker.compose.project" }}' "$cid")"
[[ "$service" == "db" && "$project" == "skillmatch-ai" ]] || fail "the container on ${PORT} is not this project's db service."
bindings="$(docker port "$cid" 5432/tcp)"
[[ "$bindings" == "${HOST}:${PORT}" ]] || fail "port 5432 is not published exclusively on ${HOST}:${PORT}."

psql_admin() { docker exec -i "$cid" psql -U skillmatch -d postgres -v ON_ERROR_STOP=1 -At "$@"; }
identity="$(psql_admin -c "select current_database() || '|' || current_setting('port')")"
[[ "$identity" == "postgres|5432" ]] || fail "unexpected admin session identity."

echo "Resetting ${TARGET_DB} on ${HOST}:${PORT} (container ${cid:0:12}, compose project ${project})."
# The literal name is used in the statements below; no pattern or variable expansion selects the database.
psql_admin -c 'DROP DATABASE IF EXISTS skillmatch_e2e WITH (FORCE)' >/dev/null
psql_admin -c 'CREATE DATABASE skillmatch_e2e OWNER skillmatch' >/dev/null
[[ "$(psql_admin -c "select count(*) from pg_database where datname = 'skillmatch_e2e'")" == "1" ]] || fail "database was not recreated."

export ConnectionStrings__SkillMatch="Host=${HOST};Port=${PORT};Database=${TARGET_DB};Username=skillmatch;Password=${password}"
cli=(dotnet run --project "$repo/src/backend/SkillMatch.Cli" -c Release --)
(cd "$repo" && "${cli[@]}" migrate && "${cli[@]}" seed && "${cli[@]}" embed --stale && "${cli[@]}" dataset verify-db)
[[ "$(docker exec -i "$cid" psql -U skillmatch -d "$TARGET_DB" -At -c 'select current_database()')" == "$TARGET_DB" ]] || fail "post-check failed."
echo "${TARGET_DB} is ready."
