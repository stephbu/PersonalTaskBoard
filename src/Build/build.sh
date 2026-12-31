#!/usr/bin/env bash
set -euo pipefail
cd "$(dirname "$0")/../.."
python3 src/Build/resolve.py "$@"
if ! test -x .dotnet/dotnet || ! test "$(.dotnet/dotnet --version 2>/dev/null)" = "$(python3 -c 'import json; print(json.load(open("global.json"))["sdk"]["version"])')"; then
  python3 src/Build/install-sdk.py
fi
bash src/Build/verify.sh
