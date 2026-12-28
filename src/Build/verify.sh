#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/../.."
# SDK 10.0.405's GitHub Source Link provider rejects 64-character revisions.
# Preserve the full revision in assembly metadata for SHA-256 checkouts.
if [[ "$(git rev-parse --show-object-format 2>/dev/null || true)" == sha256 ]]; then
  SourceRevisionId="$(git rev-parse --verify HEAD)"
  export SourceRevisionId EnableSourceControlManagerQueries=false
fi
export DOTNET_ROOT="$PWD/.dotnet" DOTNET_CLI_HOME="${TMPDIR:-/tmp}/ptb-dotnet-home" DOTNET_CLI_TELEMETRY_OPTOUT=1
export PATH="$DOTNET_ROOT:$PATH"
test -x "$DOTNET_ROOT/dotnet"
python3 src/Build/check-contracts.py
python3 src/Build/build_cache.py
node --test src/Tests/Web/*.test.mjs
npm run build --prefix src/Kanban.Web
mkdir -p src/Kanban.Server/wwwroot
cp -R src/Kanban.Web/dist/. src/Kanban.Server/wwwroot/
sh src/Build/dotnet-build.sh /tmp/ptb-publish
python3 src/Tests/test_proof_runner.py
python3 src/Tests/test_local_tls.py
dotnet run --project src/Tests/Kanban.Tests -c Release --no-build -- --human-contract "$PWD/docs/contracts/human-v1.openapi.json"
