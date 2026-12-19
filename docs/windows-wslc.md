# Windows, WSL2 and WSLC

Use a WSL2 Linux distribution for the checkout, SDK and authenticated development server. Use Microsoft's built-in `wslc.exe` to build the Linux image and run a disposable smoke check. These are candidate Windows steps. The verified container runtime is Apple Containers. Durable WSLC storage, Windows client trust and the Compose deployment are still Phase 7 checks.

## Prepare Windows

In PowerShell, run `wsl --install -d Ubuntu` as Administrator if WSL is missing. Restart if prompted and finish Ubuntu user setup. For an existing installation run the following.

```powershell
wsl --update
wsl --version
wsl --list --verbose
wslc.exe version
wslc.exe build --help
wslc.exe run --help
```

Check both version numbers. The **WSL package** needs 2.9.3 or later for WSLC. The **distribution** needs version 2 in the list. For a new distribution, use `wsl --set-default-version 2` before installing it. Back up an existing distribution before converting it. See [Microsoft's WSL container guide](https://learn.microsoft.com/en-us/windows/wsl/wsl-container) and [WSLC tutorial](https://learn.microsoft.com/en-us/windows/wsl/tutorials/wsl-containers).

## Verify the checkout in Ubuntu

Use Git with SHA-256 repository support, Python 3.12+, curl, trusted CA roots, Node 24.3+ and npm in Linux. Keep the checkout in the Linux filesystem. Start from a fresh Linux checkout so Windows binaries and dependency caches cannot mix with Linux ones.

```bash
mkdir -p ~/src
cd ~/src
git clone https://github.com/stephbu/PersonalTaskBoard.git
cd PersonalTaskBoard
git rev-parse --show-object-format
python3 src/Build/install-sdk.py
bash src/Build/verify.sh
```

Expect `sha256` and a passing host suite. The installer validates the recorded Linux SDK archive and installs under ignored `.dotnet/`. Run subsequent Bash examples from this repository root.

## Build with WSLC

Enable normal WSL interoperability so Windows executables are available from Bash. The following subshell stages only allowlisted files, supplies the pinned image references and deletes only its temporary context. Check that your CLI supports `--build-arg` and `-f` before running it.

```bash
(
  set -eu
  stage=$(mktemp -d)
  trap 'rm -rf -- "$stage"' EXIT
  python3 src/Build/container_context.py "$stage/context"
  sdk=$(python3 -c 'import json; print(json.load(open("src/Build/stack.json"))["sdkImage"])')
  runtime=$(python3 -c 'import json; print(json.load(open("src/Build/stack.json"))["runtimeImage"])')
  cd "$stage/context"
  wslc.exe build -f Dockerfile --build-arg "SDK_IMAGE=$sdk" \
    --build-arg "RUNTIME_IMAGE=$runtime" -t personaltaskboard:wsl-check .
)
```

The Dockerfile runs the Linux proofs before publishing. If WSLC cannot read the WSL working directory, resolve the interop issue before continuing. Never submit the full checkout as context. A WSL path such as `/home/alex/src` is visible to Windows as `\\wsl.localhost\Ubuntu\home\alex\src`. Inside the image the application is under `/app`.

## Disposable WSLC check

In PowerShell first compare the switches and mount syntax below with your installed `wslc.exe run --help`. This example assumes Docker-compatible spellings for these options. If a required isolation option is unavailable, stop at image verification and use the WSL2 development server below. Do not widen port exposure, mount credentials or enable privileged mode.

```powershell
$name = "ptb-smoke-" + [guid]::NewGuid().ToString("N").Substring(0,8)
wslc.exe run --rm -d --name $name --read-only --cap-drop ALL `
  --cpus 2 --memory 512m --tmpfs /tmp:rw,size=64m,mode=1777 `
  -e ASPNETCORE_URLS=http://0.0.0.0:8080 -p 127.0.0.1:18080:8080 personaltaskboard:wsl-check
if ($LASTEXITCODE -ne 0) { throw "WSLC startup failed" }
try {
  wslc.exe exec $name id
  curl.exe --retry 5 --retry-connrefused --fail http://127.0.0.1:18080/health/live
  curl.exe -sS -o NUL -w "%{http_code}" http://127.0.0.1:18080/health/ready
} finally {
  wslc.exe container stop $name
}
```

Expect a non-root UID, liveness 200 and readiness 503 because this instance has no owner or durable configuration. Verify the listener is loopback-only. This HTTP check cannot sign users in.

## Authenticated development in WSL2

Follow [Google registration](google-local-setup.md) for an exact redirect of `https://localhost:7443/signin-google`. Stage the downloaded JSON with the helper below. Use your actual private file path and verified Google principal. Keep the JSON, private key, operator settings and state outside Git and all image layers.

```bash
umask 077
python3 src/Build/configure-google.py --client-json "$HOME/private/google-client.json"
python3 src/Build/prepare-local-google.py --administrator-principal you@example.com
mkdir -p data/certs
DOTNET_CLI_HOME=/tmp/ptb-dotnet-home .dotnet/dotnet dev-certs https \
  --export-path "$PWD/data/certs/localhost.pem" --format Pem --no-password
chmod 600 data/certs/localhost.pem data/certs/localhost.key
openssl x509 -in data/certs/localhost.pem -noout -fingerprint -sha256 -dates
bash src/Build/run-local-google.sh
```

Verify the localhost certificate fingerprint before trusting the **public certificate only** in the Windows user's trusted roots. Use the Windows certificate manager and the Linux path mapping above. Trust it separately in any WSL client that uses its own trust store. Never import the private key into a browser or disable TLS verification. Remove the development trust entry when retiring the environment.

Open [setup](https://localhost:7443/setup) from Windows. Check WSL localhost forwarding and port conflicts if unreachable. Complete Google sign-in and restart the host after initial principal binding as described in [local setup](google-local-setup.md). For [Codex](codex-cli-setup.md), verify that the consenting browser can reach the CLI callback at `http://127.0.0.1:7444/callback` in the actual Windows/WSL configuration.

## Durable container acceptance

Before using WSLC for real data, verify [the mount layout](container-disk-layout.md) on Windows. Use one instance and Linux-native durable storage owned by the image UID for `/data`. Mount deployment settings, Google credentials and certificates read-only, with paths in configuration matching the container namespace. Do not put live SQLite files on `/mnt/c` or a Windows network share. Verify locking, sidecars, keys and card persistence across removal and recreation, then test snapshot recovery separately. A working WSL2 development host does not establish WSLC persistence.
