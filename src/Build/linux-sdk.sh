#!/bin/sh
# Runs only inside the disposable, digest-pinned SDK container.
set -eu
test "$(id -u)" != 0
test "$(uname -m)" = aarch64
test ! -w /input
test ! -w /
grep -Eq '^CapEff:[[:space:]]+0+$' /proc/self/status
test -w /packages && test -w /output
echo "SDK isolation verified: uid=$(id -u), read-only root and input, no effective capabilities"
export HOME=/tmp/home DOTNET_CLI_HOME=/tmp/home DOTNET_CLI_TELEMETRY_OPTOUT=1
export NUGET_PACKAGES=/packages
mkdir -p "$HOME" /tmp/source
cp -R /input/. /tmp/source/
cd /tmp/source
sh src/Build/dotnet-build.sh /tmp/publish
cp -R /tmp/publish /output/app
if [ "$1" = proof ]; then
    cp -R src/Tests/Kanban.Tests/bin/Release /output/tests
fi
echo "PASS Linux SDK tests and publish"
