#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/../.."
export DOTNET_ROOT="$PWD/.dotnet" DOTNET_CLI_HOME="${TMPDIR:-/tmp}/ptb-dotnet-home" DOTNET_CLI_TELEMETRY_OPTOUT=1
export KANBAN_CONFIG_FILE="${1:-$PWD/data/local-settings.json}"
exec "$DOTNET_ROOT/dotnet" run --project src/Kanban.Server --configuration Release --no-build --no-launch-profile -- --webroot "$PWD/src/Kanban.Server/wwwroot"
