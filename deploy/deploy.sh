#!/bin/bash
# Installs, updates or rolls back the demo: sudo ./deploy.sh <version>
# Expects skillmatch-<version>.tar.gz and its .sha256 next to this script, unless that version is already loaded.
set -euo pipefail
version=${1:?Usage: sudo ./deploy.sh <version>}
[[ $version =~ ^[A-Za-z0-9._-]+$ ]] || { echo "Invalid version" >&2; exit 1; }
[ "$(id -u)" = 0 ] || { echo "Run with sudo" >&2; exit 1; }
source_dir=$(cd "$(dirname "$0")" && pwd)
app=/opt/skillmatch
umask 077
exec 8>/run/skillmatch-deploy.lock
flock -n 8 || { echo "Another deployment is running" >&2; exit 1; }

compose() { docker compose --env-file secrets.env --env-file version.env -f compose.prod.yaml "$@"; }

# Amazon Linux has no Docker Compose package, so the official arm64 file is uploaded with the release (v5.8.1).
if ! docker compose version >/dev/null 2>&1; then
  echo "e169103deb35aa6633a78eca0a2a0658275d573dd689a33c839c71badfa00cce  $source_dir/docker-compose-linux-aarch64" | sha256sum -c
  install -D -o root -g root -m 0755 "$source_dir/docker-compose-linux-aarch64" /usr/local/lib/docker/cli-plugins/docker-compose
fi

# 1. Images
if ! docker image inspect "skillmatch-api:$version" "skillmatch-web:$version" >/dev/null 2>&1; then
  (cd "$source_dir" && sha256sum -c "skillmatch-$version.tar.gz.sha256")
  docker load -i "$source_dir/skillmatch-$version.tar.gz"
fi

# 2. Close the site, then install root-owned files and first-time passwords
systemctl stop skillmatch 2>/dev/null || true
exec 9>/run/skillmatch.lock   # shared with run.sh: the site can't open until this is released in step 5
flock -w 60 9 || { echo "The demo is still being started by another command" >&2; exit 1; }
trap 'docker rm -f skillmatch-demo-prepare-1 >/dev/null 2>&1 || true' EXIT
install -d -o root -g root -m 0755 $app
install -d -o root -g root -m 0700 $app/backups
if [ "$source_dir" != "$app" ]; then
  install -o root -g root -m 0644 "$source_dir/compose.prod.yaml" $app/
  install -o root -g root -m 0755 "$source_dir/run.sh" "$source_dir/deploy.sh" $app/
  install -o root -g root -m 0644 "$source_dir/skillmatch.service" /etc/systemd/system/skillmatch.service
fi
cd $app
if [ ! -f secrets.env ]; then
  random() { od -An -N24 -tx1 /dev/urandom | tr -d ' \n'; }
  printf 'DB_OWNER_PASSWORD=%s\nDB_WEB_PASSWORD=%s\n' "$(random)" "$(random)" > secrets.env
fi
previous=$(sed -n 's/^SKILLMATCH_VERSION=//p' version.env 2>/dev/null || true)
echo "SKILLMATCH_VERSION=$version" > version.env

# 3. Model (first time only). Uses the host network because the model network has no internet access.
compose pull --quiet db ollama
compose create db ollama >/dev/null
ollama_image=$(compose config --images ollama | grep '^ollama/')
if ! docker run --rm -v skillmatch-demo_ollama_models:/models:ro --entrypoint test "$ollama_image" \
     -f /models/manifests/registry.ollama.ai/library/embeddinggemma/latest; then
  docker run --rm --network host -e OLLAMA_HOST=127.0.0.1:11435 -e OLLAMA_MODELS=/models \
    -v skillmatch-demo_ollama_models:/models --entrypoint /bin/sh "$ollama_image" \
    -c 'umask 022; ollama serve >/tmp/log 2>&1 & for i in $(seq 30); do ollama list >/dev/null 2>&1 && break; sleep 1; done; ollama pull embeddinggemma:latest'
fi

# 4. Database: back up, migrate, create the read-only login, add the fictional data
compose up -d --wait db ollama
if [ -n "$previous" ]; then
  compose exec -T db pg_dump -U skillmatch -Fc skillmatch_demo > "backups/$(date -u +%Y%m%dT%H%M%SZ)-$previous.dump"
  ls -1t backups/*.dump | tail -n +6 | xargs -r rm --
fi
compose run --rm -T cli migrate
web_password=$(sed -n 's/^DB_WEB_PASSWORD=//p' secrets.env)
compose exec -T db psql -v ON_ERROR_STOP=1 -q -U skillmatch skillmatch_demo <<SQL
SELECT 'CREATE ROLE skillmatch_web' WHERE NOT EXISTS (SELECT FROM pg_roles WHERE rolname = 'skillmatch_web') \gexec
ALTER ROLE skillmatch_web LOGIN NOSUPERUSER NOCREATEDB NOCREATEROLE PASSWORD '$web_password';
ALTER ROLE skillmatch_web SET default_transaction_read_only = on;
REVOKE CREATE, TEMPORARY ON DATABASE skillmatch_demo FROM PUBLIC;
REVOKE ALL ON SCHEMA public FROM PUBLIC;
-- Close what every PostgreSQL login gets by default: the spare databases and creating large objects.
REVOKE CONNECT, TEMPORARY ON DATABASE postgres, template1 FROM PUBLIC;
REVOKE EXECUTE ON FUNCTION lo_creat(integer), lo_create(oid), lo_from_bytea(oid, bytea), lo_open(oid, integer), lowrite(integer, bytea), lo_put(oid, bigint, bytea), lo_unlink(oid) FROM PUBLIC;
GRANT USAGE ON SCHEMA public TO skillmatch_web;
GRANT SELECT ON ALL TABLES IN SCHEMA public TO skillmatch_web;
SQL
compose run --rm -T cli seed

# Embeddings. Employees are saved one at a time, so rerunning this script continues where it stopped.
compose up -d --wait prepare
total=0 failures=0 deadline=$((SECONDS + 4 * 3600))
for id in $(compose exec -T db psql -At -U skillmatch skillmatch_demo -c 'SELECT id FROM employees WHERE archived_at IS NULL ORDER BY id'); do
  [ $SECONDS -lt $deadline ] || { echo "Embedding took over 4 hours. Run this again to continue." >&2; exit 1; }
  reply=$(compose exec -T prepare wget -qO- -T 660 --header 'Content-Type: application/json' \
    --post-data "{\"entityType\":\"employee\",\"entityId\":\"$id\"}" http://127.0.0.1:8080/api/embeddings/refresh </dev/null || true)
  if [[ $reply == *'"failed":0,'* ]]; then
    total=$((total + 1)) failures=0
    [ $((total % 10)) -ne 0 ] || echo "Employee vectors ready: $total"
  else
    failures=$((failures + 1))
    echo "Employee $id failed: ${reply:0:300}" >&2
    [ $failures -lt 3 ] || { echo "Three failures in a row. The site stays closed." >&2; exit 1; }
  fi
done
compose rm -sf prepare
# The five development projects, and any employee that failed above. Test projects are always skipped.
compose run --rm -T cli embed --stale || { echo "Embeddings are incomplete. The site stays closed." >&2; exit 1; }
compose run --rm -T cli dataset verify-db

# 5. Open the site through run.sh, which repeats the checks
systemctl daemon-reload
systemctl enable skillmatch >/dev/null
systemctl reset-failed skillmatch 2>/dev/null || true
flock -u 9
systemctl restart skillmatch
for _ in $(seq 90); do
  if [ -n "$(docker ps -q --filter name=skillmatch-demo-web-1 --filter health=healthy --filter "ancestor=skillmatch-web:$version")" ]; then
    echo "Version $version is open."
    # Remember the last two versions that really opened, and delete images of any other.
    { echo "$version"; grep -vxF "$version" opened.txt 2>/dev/null || true; } | head -2 > opened.new
    mv opened.new opened.txt
    docker images --format '{{.Repository}}:{{.Tag}}' | grep -E '^skillmatch-(api|web):' \
      | while IFS= read -r image; do grep -qxF "${image#*:}" opened.txt || docker rmi "$image"; done
    exit 0
  fi
  sleep 5
done
echo "The site did not open. See: journalctl -u skillmatch" >&2
exit 1
