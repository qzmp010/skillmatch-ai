#!/bin/bash
# Checks what the public site allows and refuses: ./smoke.sh <base-url>
# Uses about 40 API requests; wait a minute between runs.
set -uo pipefail
base=${1:?Usage: smoke.sh <base-url>}
base=${base%/}
run=20261210T072239Z-test-formal-b9dc24b59e98
failed=0

check() { # expected-status method path [body]
  local args=(-s -o /dev/null -w '%{http_code}' --path-as-is --max-time 40 -X "$2")
  [ "$2" = HEAD ] && args+=(-I)
  [ $# -ge 4 ] && args+=(-H 'Content-Type: application/json' -d "$4")
  local code
  code=$(curl "${args[@]}" "$base$3")
  if [[ $code =~ ^($1)$ ]]; then echo "ok    $code $2 $3"; else echo "FAIL  $code $2 $3 (expected $1)"; failed=1; fi
}
first_id() { curl -s "$base$1" | grep -oE '"id":"[0-9a-f-]{36}"' | head -1 | cut -d'"' -f4; }

employee=$(first_id '/api/employees?pageSize=1')
project=$(first_id '/api/projects?pageSize=1')

echo "Allowed"
for path in / /employees /compare /evaluation /status /api/health /api/employees /api/projects /api/skills \
  /api/matches/options /api/evaluations "/api/evaluations/$run" "/api/employees/$employee" "/api/projects/$project"; do
  check 200 GET "$path"
done
check '400|409' POST /api/matches '{}'

echo "Refused"
for path in /api/employees /api/projects /api/skills /api/embeddings/refresh /api/health/embedding-verification /api/ai/extract-skills; do
  check 403 POST "$path" '{}'
done
check 403 POST "/api/skills/$employee/aliases" '{}'
for path in "/api/employees/$employee" "/api/projects/$project"; do
  check 403 PUT "$path" '{}'
  check 403 DELETE "$path"
done
for path in /api /api/ai/status /api/evaluations/extraction-smoke /api/evaluations/other /openapi/v1.json; do
  # /openapi isn't an API path, so it returns the React page rather than the API description.
  case $path in /openapi*) check 200 GET "$path" ;; *) check 403 GET "$path" ;; esac
done
check 403 POST /API/Employees '{}'
check 403 POST /%61pi/employees '{}'
check '403|405' POST //api/employees '{}'
check '403|405' POST /x/../api/employees '{}'
check 404 GET /assets/missing.js
check 413 POST /api/matches "{\"pad\":\"$(printf 'x%.0s' $(seq 3000))\"}"

[[ $(curl -s "$base/openapi/v1.json") == *'"openapi"'* ]] && { echo "FAIL  API description is public"; failed=1; }
[ $failed = 0 ] && echo "All checks passed." || echo "Some checks FAILED."
exit $failed
