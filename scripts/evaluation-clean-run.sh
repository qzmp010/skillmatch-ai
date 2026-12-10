#!/usr/bin/env bash
# SM-06 clean-build procedure for the freeze (Stage 2) and the formal run (Stage 3); D92.
#
#   bash scripts/evaluation-clean-run.sh <expected-full-commit> -- <skillmatch CLI arguments>
#
# 1. Verifies the repository: HEAD equals the expected commit, and the tree is clean (no tracked change, no untracked,
#    non-ignored file). Refuses experiment-setting overrides in the environment (Ollama__*, Embedding__*, Matching__*).
# 2. Clones that exact commit into a new temporary directory (nothing from the working tree, bin/ or obj/ is reused)
#    and does a clean Release restore and build there, with the pinned SDK (global.json) and package versions
#    (Directory.Packages.props, central transitive pinning). The owner's Debug outputs are never touched.
# 3. Checks that the built Core, Infrastructure and CLI assemblies embed the expected commit. This is a consistency
#    check, not proof of binary integrity; the build record lists the SHA-256 of each assembly.
# 4. Runs the freshly built CLI directly (`dotnet <out>/skillmatch.dll ... --repo <repo>`), so no further build
#    happens. The CLI re-verifies the tree, the freeze and the embedded commit itself.
# 5. Writes a build record (commands, SDK, hashes, exit code) to artifacts/evaluation/dev/build-records/ (gitignored).
#
# Nothing is deleted. The temporary build directory is left in place for inspection (its path is printed).
set -euo pipefail

if [[ $# -lt 3 || "$2" != "--" ]]; then
  echo "usage: bash scripts/evaluation-clean-run.sh <expected-full-commit> -- <skillmatch CLI arguments>" >&2
  exit 2
fi

expected="$1"
shift 2
if [[ ! "$expected" =~ ^[0-9a-f]{40}$ ]]; then
  echo "refused: the expected commit must be a full 40-character lowercase SHA." >&2
  exit 2
fi

for arg in "$@"; do
  if [[ "$arg" == "--repo" ]]; then
    echo "refused: do not pass --repo; the script sets it to this repository." >&2
    exit 2
  fi
done

repo="$(git rev-parse --show-toplevel)"
head="$(git -C "$repo" rev-parse HEAD)"
if [[ "$head" != "$expected" ]]; then
  echo "refused: HEAD is $head, not the expected commit $expected." >&2
  exit 1
fi

dirty="$(git -C "$repo" status --porcelain=v1 --untracked-files=all)"
if [[ -n "$dirty" ]]; then
  echo "refused: the working tree is not clean (tracked changes or untracked files):" >&2
  echo "$dirty" | head -20 >&2
  exit 1
fi

overrides="$(env | cut -d= -f1 | grep -E '^(Ollama|Embedding|Matching)__' || true)"
if [[ -n "$overrides" ]]; then
  echo "refused: experiment settings are overridden in the environment: $(echo "$overrides" | tr '\n' ' ')" >&2
  exit 1
fi

build="$(mktemp -d "${TMPDIR:-/tmp}/skillmatch-eval-build.XXXXXX")"
src="$build/src"
out="$build/out"
record="$build/build-record.txt"
started="$(date -u +%Y-%m-%dT%H:%M:%SZ)"

git clone --quiet --no-checkout "$repo" "$src"
git -C "$src" checkout --quiet --detach "$expected"
if [[ "$(git -C "$src" rev-parse HEAD)" != "$expected" || -n "$(git -C "$src" status --porcelain=v1 --untracked-files=all)" ]]; then
  echo "refused: the clean clone is not exactly $expected." >&2
  exit 1
fi

cli_project="src/backend/SkillMatch.Cli/SkillMatch.Cli.csproj"
sdk="$(cd "$src" && dotnet --version)"
(cd "$src" && dotnet restore "$cli_project" && dotnet build "$cli_project" -c Release --no-restore --no-incremental -o "$out")

for assembly in skillmatch.dll SkillMatch.Core.dll SkillMatch.Infrastructure.dll; do
  if ! LC_ALL=C grep -a -q "+${expected}" "$out/$assembly"; then
    echo "refused: $assembly does not embed commit $expected." >&2
    exit 1
  fi
done

{
  echo "SkillMatch SM-06 clean build record (D92)"
  echo "started_utc: $started"
  echo "repository: $repo"
  echo "expected_commit: $expected"
  echo "repository_head: $head (clean tree verified)"
  echo "clone: $src (git clone --no-checkout; checkout --detach $expected; clean)"
  echo "sdk: $sdk"
  echo "restore: dotnet restore $cli_project"
  echo "build: dotnet build $cli_project -c Release --no-restore --no-incremental -o $out"
  echo "embedded_commit_check: skillmatch.dll, SkillMatch.Core.dll, SkillMatch.Infrastructure.dll contain +$expected"
  for assembly in skillmatch.dll SkillMatch.Core.dll SkillMatch.Infrastructure.dll; do
    echo "sha256 $assembly: $(shasum -a 256 "$out/$assembly" | cut -d' ' -f1)"
  done
  echo "execute: dotnet $out/skillmatch.dll $* --repo $repo"
} > "$record"
cat "$record"

set +e
dotnet "$out/skillmatch.dll" "$@" --repo "$repo"
code=$?
set -e

echo "exit_code: $code" >> "$record"
echo "finished_utc: $(date -u +%Y-%m-%dT%H:%M:%SZ)" >> "$record"
records="$repo/artifacts/evaluation/dev/build-records"
mkdir -p "$records"
cp "$record" "$records/$(date -u +%Y%m%dT%H%M%SZ)-${expected:0:12}.txt"
echo "Build directory (left in place): $build"
echo "Build record: $records (gitignored)"
exit "$code"
