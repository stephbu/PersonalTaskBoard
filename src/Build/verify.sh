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
"$DOTNET_ROOT/dotnet" build PersonalTaskBoard.sln --configuration Release -p:RestoreLockedMode=true --disable-build-servers -m:1
"$DOTNET_ROOT/dotnet" run --project src/Tests/Kanban.Tests --configuration Release --no-build
python3 src/Build/check-contracts.py
npm ci --prefix src/Kanban.Web --ignore-scripts
node --test src/Tests/Web/*.test.mjs
npm run build --prefix src/Kanban.Web
mkdir -p src/Kanban.Server/wwwroot
cp -R src/Kanban.Web/dist/. src/Kanban.Server/wwwroot/
"$DOTNET_ROOT/dotnet" publish src/Kanban.Server --configuration Release --no-restore --disable-build-servers -m:1 --output /tmp/ptb-publish
