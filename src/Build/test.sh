#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/../.."

usage() {
  echo "Usage: bash src/Build/test.sh list | backend SUITE [SUITE ...] | backend --all | web [TEST ...] | browser [TEST ...] | contracts | local-tls" >&2
}

if [[ $# -lt 1 ]]; then usage; exit 2; fi
command=$1
shift

backend_build() {
  if [[ "$(git rev-parse --show-object-format 2>/dev/null || true)" == sha256 ]]; then
    SourceRevisionId="$(git rev-parse --verify HEAD)"
    export SourceRevisionId EnableSourceControlManagerQueries=false
  fi
  export DOTNET_ROOT="$PWD/.dotnet" DOTNET_CLI_HOME="${TMPDIR:-/tmp}/ptb-dotnet-home" DOTNET_CLI_TELEMETRY_OPTOUT=1
  export PATH="$DOTNET_ROOT:$PATH"
  if [[ ! -x "$DOTNET_ROOT/dotnet" ]]; then
    echo "Repository SDK missing; run bash src/Build/build.sh first." >&2
    exit 1
  fi
  dotnet build src/Tests/Kanban.Tests/Kanban.Tests.csproj -c Release -p:RestoreLockedMode=true --disable-build-servers -m:1
}

proof() {
  dotnet run --project src/Tests/Kanban.Tests -c Release --no-build -- "$@"
}

case "$command" in
  list)
    if [[ $# -ne 0 ]]; then usage; exit 2; fi
    backend_build
    echo "Backend suites:"
    proof --list-suites
    echo "Web tests:"
    for path in src/Tests/Web/*.test.mjs; do
      name=${path##*/}
      echo "${name%.test.mjs}"
    done
    ;;
  backend)
    if [[ $# -eq 0 ]]; then usage; exit 2; fi
    backend_build
    if [[ $# -eq 1 && $1 == --all ]]; then proof; else proof --suite "$@"; fi
    ;;
  web)
    if [[ $# -eq 0 ]]; then
      node --test src/Tests/Web/*.test.mjs
    else
      paths=()
      for name in "$@"; do
        if [[ ! $name =~ ^[A-Za-z0-9_-]+$ || ! -f "src/Tests/Web/$name.test.mjs" ]]; then
          echo "Unknown web test: $name" >&2
          exit 2
        fi
        paths+=("src/Tests/Web/$name.test.mjs")
      done
      node --test "${paths[@]}"
    fi
    ;;
  browser)
    paths=()
    if [[ $# -eq 0 ]]; then
      paths=(src/Tests/Web/*.browser.cjs)
    else
      for name in "$@"; do
        if [[ ! $name =~ ^[A-Za-z0-9_-]+$ || ! -f "src/Tests/Web/$name.browser.cjs" ]]; then
          echo "Unknown browser test: $name" >&2
          exit 2
        fi
        paths+=("src/Tests/Web/$name.browser.cjs")
      done
    fi
    node --test --test-concurrency=1 "${paths[@]}"
    ;;
  contracts)
    if [[ $# -ne 0 ]]; then usage; exit 2; fi
    python3 src/Build/check-contracts.py
    backend_build
    proof --human-contract "$PWD/docs/contracts/human-v2.openapi.json"
    ;;
  local-tls)
    if [[ $# -ne 0 ]]; then usage; exit 2; fi
    python3 src/Tests/test_local_tls.py
    ;;
  *)
    usage
    exit 2
    ;;
esac
