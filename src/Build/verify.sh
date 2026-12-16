#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/../.."
export DOTNET_ROOT="$PWD/.dotnet" DOTNET_CLI_HOME="${TMPDIR:-/tmp}/ptb-dotnet-home" DOTNET_CLI_TELEMETRY_OPTOUT=1
"$DOTNET_ROOT/dotnet" build PersonalTaskBoard.sln --configuration Release -p:RestoreLockedMode=true --disable-build-servers -m:1
"$DOTNET_ROOT/dotnet" run --project src/Tests/Kanban.Tests --configuration Release --no-build
python3 src/Build/check-contracts.py
npm ci --prefix src/Kanban.Web --ignore-scripts
npm run build --prefix src/Kanban.Web
mkdir -p src/Kanban.Server/wwwroot
cp -R src/Kanban.Web/dist/. src/Kanban.Server/wwwroot/
"$DOTNET_ROOT/dotnet" publish src/Kanban.Server --configuration Release --no-restore --disable-build-servers -m:1 --output /tmp/ptb-publish
