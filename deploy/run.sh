#!/bin/bash
# Starts the demo in a safe order and watches it. Run by skillmatch.service as root.
#   1. public site stopped   2. private startup check   3. embedding closed   4. public site opened
# If any container stops, this script exits and systemd repeats the whole sequence.
set -euo pipefail
cd "$(dirname "$(readlink -f "$0")")"

compose() { docker compose --env-file secrets.env --env-file version.env -f compose.prod.yaml "$@"; }
fail() { echo "ERROR: $*" >&2; exit 1; }

# One lock covers startup, public operation and the private steps of deploy.sh, so embedding can never be
# enabled by one command while another has the site open. The system releases it when the process ends.
exec 9>/run/skillmatch.lock
if [ "${1:-}" = stop ]; then
  compose stop -t 10 web   # closing the site is always allowed
  flock -w 20 9 || { echo "Site closed. Another operation is using the other containers."; exit 0; }
  compose stop -t 30
  exit 0
fi
flock -n 9 || fail "another startup or deployment is running"
compose stop -t 10 web
# Remove maintenance containers left by an interrupted deployment; they can generate embeddings.
docker ps -aq --filter label=com.docker.compose.project=skillmatch-demo --filter label=com.docker.compose.oneoff=True | xargs -r docker rm -f >/dev/null
compose rm -sf prepare

export GATE_MODE=startup
compose up -d --wait --pull never db ollama gate

status=$(compose run --rm -T cli embed --status)
echo "$status"
grep -q 'employees: current 80, stale 0, missing 0, invalid 0$' <<<"$status" || fail "employee vectors are not ready"
grep -q 'projects:  current 5, stale 0, missing 0, invalid 0$' <<<"$status" || fail "project vectors are not ready"
compose run --rm -T cli dataset verify-db | tail -1

# A fresh API container runs its one real embedding check through the open gateway.
compose up -d --wait --pull never --force-recreate --no-deps api
health=
for _ in $(seq 60); do
  health=$(compose exec -T api wget -qO- http://127.0.0.1:8080/api/health || true)
  case $health in '{"status":"ok"'*) break ;; esac
  sleep 3
done
case $health in '{"status":"ok"'*) ;; *) fail "startup check did not pass: $health" ;; esac

export GATE_MODE=public
compose up -d --wait --pull never --force-recreate --no-deps gate
reply=$(compose exec -T api wget -S -O /dev/null --post-data='{}' http://gate:11434/api/embed 2>&1 || true)
grep -q ' 403 ' <<<"$reply" || fail "the gateway still accepts embedding requests"

compose up -d --wait --pull never --no-deps web
echo "Demo is open."

# Wait for the first container to stop. This uses no CPU while everything is running.
for service in db ollama gate api web; do
  docker wait "$(compose ps -q "$service")" >/dev/null 9>&- &
done
wait -n
fail "a container stopped"
