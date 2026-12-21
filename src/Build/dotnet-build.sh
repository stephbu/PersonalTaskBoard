#!/bin/sh
# Run at solution root after staging the frontend. The caller selects the SDK.
set -eu
test -s src/Kanban.Server/wwwroot/index.html
dotnet build PersonalTaskBoard.sln -c Release -p:RestoreLockedMode=true --disable-build-servers -m:1
dotnet run --project src/Tests/Kanban.Tests -c Release --no-build
dotnet publish src/Kanban.Server -c Release --no-restore --disable-build-servers -m:1 -o "${1:?publish directory required}"
