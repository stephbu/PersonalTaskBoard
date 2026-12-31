# Phase 0 local build

Prerequisites: Python 3.12+, curl with a working system TLS trust store, Node 24.3+ and npm. Run from repository root:

For focused backend, web and contract commands, see the [test strategy](test-strategy.md).

```sh
bash src/Build/build.sh
```

In SHA-256 Git checkouts, `verify.sh` skips automatic source control queries because the SDK 10.0.405 GitHub Source Link provider rejects 64-character commit IDs. It passes the full HEAD revision to MSBuild for assembly metadata. Source Link navigation is unavailable for those builds.

The entry point uses the stack recorded in `src/Build/stack.json` and rechecks upstream only when the last successful check is more than 7 days old. To check immediately, run the following. Do this before a release and when a security patch is announced:

```sh
bash src/Build/build.sh --refresh
```

The last check time is kept in the untracked `.dotnet/stack-checked`; without it, `resolvedUtc` in stack.json counts, so a recent clone does not check again. Tracked files change only when the stack does. If an automatic check cannot reach upstream, it warns and builds with the recorded stack, then tries again on the next run. With `--refresh`, or with no recorded stack, this failure stops the build. Integrity failures, such as a mismatched or incomplete image manifest, always stop it.

A check resolves the latest stable supported LTS channel from Microsoft's [release index](https://builds.dotnet.microsoft.com/dotnet/release-metadata/releases-index.json), selects the release containing that SDK, obtains its ASP.NET version and content-addressed Microsoft image manifests, and generates global.json, Directory.Build.props and stack.json together. No fallback to installed/unsupported SDKs. The SDK archive is verified against Microsoft's SHA-512 before extraction. Installs stay under ignored `.dotnet/`; nothing is installed globally. Do not commit SDK binaries. verify.sh always uses the recorded stack without checking upstream. Advancing a framework major may require deliberate compatible package/lockfile updates; failure blocks publishing.

```sh
bash src/Build/verify.sh
.dotnet/dotnet run --project src/Kanban.Server --no-launch-profile
```

`verify.sh` checks contracts, installs locked frontend dependencies, runs web tests and builds production assets. The host, Apple SDK container and portable Dockerfile share `src/Build/dotnet-build.sh`. It runs `dotnet build` with locked restore, runs the executable proofs against that build and publishes the server without restoring again. Native verification uses the repository SDK and publishes to `/tmp/ptb-publish`.

The public shell and liveness endpoint carry no private data. Readiness returns 503 because no storage/config/authentication is initialized. There are no domain, OAuth, Google or MCP routes or test login bypasses. Do not use this scaffold as a working board deployment. Default ASP.NET request logs are suppressed to avoid future query-string secrets. Full OTel exporters and readiness checks are later deliverables.

## Dependencies

The Phase 1 SQLite implementation and acceptance evidence are in [phase-1-sqlite.md](phase-1-sqlite.md). The reviewed Phase 1 baseline has 65 SQLite assertions. [Phase 2](phase-2-workers.md) adds 84 worker assertions and durable encrypted-replay restart coverage; all run alongside the eight original envelope checks.

Backend Phase 0 used only the SDK/shared ASP.NET framework (exact versions/digests in src/Build/stack.json), System.Text.Json, crypto and TimeProvider. The executable proof runner has no test-framework dependency. NuGet lockfiles establish the initial empty dependency baseline. First-party Microsoft.Data.Sqlite 10.0.16 is now installed for Phase 1; official ModelContextProtocol.AspNetCore to Phase 4; first-party Google/OIDC and necessary OTel instrumentation/export packages to their implementing phases. Resolve and record those exact versions when actually added; no unused identity-server/proxy/framework packages are installed.

Frontend direct dependencies are exact pins in package.json and full resolved integrity-bearing closure in package-lock.json: React/React DOM render the UI; TypeScript checks it; Vite bundles static production assets; React type packages support compilation. Frontend upgrades are deliberate reviewed lockfile changes, independent of .NET LTS floating. Node/npm versions and audit evidence are recorded in phase-0-evidence.md.

## Image scaffold

Build the frontend before staging. The staging script copies the current Vite output from `src/Kanban.Web/dist` into `src/Kanban.Server/wwwroot` **inside the build context**. It rejects missing frontend output and excludes old hashed bundles accumulated in the host webroot. Run `python3 src/Build/test_container_context.py` to check the allowlist, symlink rejection, missing-build failure and permissions. The local Google sign-in script still uses the host webroot populated by `verify.sh`.

After a successful build, stage the explicit source allowlist before handing inputs to any engine. Use a new directory under ignored `work/` (Apple Containers 1.2.0 omitted nested inputs from system-temporary staging in this environment). Do not pass the entire repository as the context. Supply both references from stack.json:

```sh
python3 src/Build/container_context.py work/container-image
docker build -f work/container-image/Dockerfile \
  --build-arg SDK_IMAGE="$(python3 -c 'import json; print(json.load(open("src/Build/stack.json"))["sdkImage"])')" \
  --build-arg RUNTIME_IMAGE="$(python3 -c 'import json; print(json.load(open("src/Build/stack.json"))["runtimeImage"])')" \
  -t personaltaskboard:phase0 work/container-image
```

The staging command fails if its destination exists; remove only that owned staging directory after use. The allowlist accepts required .NET source/project/lock files and known Vite asset types, rejects symlinks and excludes local state before it reaches the engine. `.dockerignore` supplies additional secret/data exclusions. Expand the allowlist deliberately when new build inputs are introduced.

Docker packaging/mount permissions and WSL2 persistence remain Phase 7 acceptance gates. /app is immutable; /data/db includes SQLite sidecars; /data/keys is durable restricted security state; /data/snapshots and /data/staging are never static roots. /certs and /run/secrets are read-only operator inputs. Snapshot export is logical and sanitized, never a recursive volume copy. This scaffold does not access those paths yet.

## Apple Containers on macOS

On Apple silicon, build the frontend locally with `bash src/Build/verify.sh`, then run the Apple Containers test:

```sh
container system start --enable-kernel-install
python3 src/Build/test-apple-containers.py
```

The Apple runner starts the pinned Linux ARM64 SDK directly with `container run --rm`. It needs no nested daemon or engine socket. The non-root process has a read-only root and staged source, zero effective capabilities, 2 CPUs, 2 GiB RAM and 768 MiB of temporary filesystem space. The only writable host mounts are temporary output and `work/cache/nuget-linux-arm64`. A host lock serializes SDK runs sharing that package directory. Host npm uses `work/cache/npm`. Keep these ignored caches private to trusted builds.

BuildKit assembles published files with `src/Deploy/Dockerfile.apple`. The demo also packages a separate SQLite proof target from the same compilation. After restart checks, the smoke runner tags the tested image with a unique `docker.io/library/personaltaskboard:ptb-phase0-<id>-verified` reference, verifies its digest and removes its temporary build tag. No registry push occurs. The shared builder and cached SDK image persist.

The runner stages a minimal context, exports the actual COPY inputs to audit harmless exclusion canaries, and runs context/symlink regression tests. Runtime checks use a uniquely named container on loopback port 5189: non-root identity, read-only root, all Linux capabilities dropped, 2 CPUs, 512 MiB memory, nofile 1024, nproc 128 and a 64 MiB tmpfs at /tmp. It checks effective PID 1 capabilities/limits, denied writes to /app and /etc, permitted scratch writes, failure when scratch capacity is exceeded, frontend/liveness/readiness, absent domain routes and all checks again after stop/start. Runtime NoNewPrivs/Seccomp values are reported rather than assumed. The test container is deleted afterward; the image and shared builder remain available. This is Phase 0 image evidence, not SQLite persistence, TLS or authenticated client certification. Ensure port 5189 is free.

The latest security audit, fixes and runtime limitations are recorded in [container-security-review.md](container-security-review.md). The runner labels the image with the current Git revision and dirty-state indicator; uncommitted test images are not release provenance.

The current empty-database schema is version 6. Existing schema-4 and schema-5 databases are refused; no upgrade is implemented. Use disposable proof data and preserve existing data unless its owner explicitly authorizes disposal. Builds use one MSBuild node with build-server reuse disabled after intermittent host worker startup failures.

### Distinguishing runtime size from build storage

On Apple container 1.2.0, use `container image list --verbose` for individual image sizes and `container system df` for aggregate engine storage. The runtime stage copies only published output onto the pinned ASP.NET image. For demo revision `52977d6`, the ARM64 distroless extra base was 75.8 MB and the finished image was 107 MB. Repeated builds also store SDK layers, test output, build cache and older content.

Inspect `container list --all` before retiring images. When the Apple builder is already running, preview this project's cache with the following read-only command.

```sh
container exec buildkit buildctl du --verbose --filter 'description~=PersonalTaskBoard[.]sln|Kanban[.]Server/wwwroot|Tests/Kanban[.]Tests'
```

Verify every match against the Dockerfile before using an equivalent scoped filter with `buildctl prune` and an age threshold. Preserve the current stack, running images, demo proof image, shared builder and volumes. Remove only identified obsolete image references. Compare host free space before and after with `df -h .`. Engine and builder figures can overlap, and guest file removal may not immediately return host disk space.

During the Members review on Apple container 1.2.0, `container image delete personaltaskboard:phase0` retired the previous test image after verifying it was unused. The engine reported 36.84 GB reclaimed. The project filter above with `buildctl prune --keep-duration 12h` reported 1.63 GB of builder cache. Host free space rose from 544 MiB to 35 GiB. The demo, proof image, pinned bases, shared builder and both active volumes were preserved.

### Disposable SDK verification

Apple container 1.2.0 on ARM64 used SDK 10.0.405 and ASP.NET 10.0.16 Azure Linux distroless-extra with [pinned digests](../src/Build/stack.json). The working tree included uncommitted changes.

- `bash src/Build/verify.sh` passed contract checks, 20 web tests, production asset compilation, .NET proofs and publish. `python3 src/Build/test_container_context.py` passed eight checks, including rejection of linked Apple assembly inputs.
- `python3 src/Build/test-apple-containers.py` passed cold and warm Linux builds, SDK isolation, runtime hardening and restart checks. The SDK reported a workload verification advisory, with zero compiler warnings or errors. The runtime reported UID 1654, zero effective capabilities, NoNewPrivs 0 and Seccomp 0.
- Temporary demo images built via `demo.build()` passed `demo.verify_volume()` on a separate ext4 volume. `python3 src/Build/demo.py check` confirmed the existing HTTPS demo remained ready. The portable multi-stage Docker build was not run separately.

Measured with `df -k .`, `du -sk`, `container system df` and `container exec buildkit buildctl du`. These are shared machine totals. Apple reclaimed stale snapshots during tag cleanup, so the change in free space cannot be attributed solely to the new build.

| Storage | Before restructuring | Before warm repeat | After warm repeat |
| --- | ---: | ---: | ---: |
| Free host space | 27.12 GiB | 32.64 GiB | 32.45 GiB |
| Engine images | 14.77 GB | 12.72 GB | 12.72 GB |
| BuildKit cache | 13.46 GB | 13.79 GB | 13.85 GB |
| Builder rootfs allocated on host | 55.38 GiB | 55.87 GiB | 55.96 GiB |

The warm repeat reused all 20 NuGet packages. Host caches occupied 81 MiB for Linux NuGet and 29 MiB for npm. The runtime image was 95.1 MB. Snapshot disk use stayed flat on repeat, while the shared builder file grew about 99 MiB. Disposing of the SDK container does not compact the existing builder disk.

### One-time builder disk reclamation

After confirming all 91 builds were complete, we ran `container builder stop`, `container builder delete` and `container builder start --cpus 2 --memory 2G` on Apple container 1.2.0. This removes shared build history and cache across projects. Reserve it for deliberate maintenance.

The builder rootfs fell from 56.08 GiB to 1.32 GiB, settling at 2.03 GiB after repeating the verification commands above. BuildKit cache fell from 13.90 GB to 485.67 MB. Host free space changed from 31.95 to 94.82 GiB, including unrelated filesystem activity. The nine images and two demo volumes remained. Host, Linux restart, isolated SQLite volume and live HTTPS checks passed. Smoke image digest was `sha256:635d4ebef963df47a95aaee9f32362c8bbc3efc07cc432a361cf334fada80917`.

## Azure Linux distroless

The final Dockerfile stage uses Microsoft's [Azure Linux ASP.NET image](https://github.com/dotnet/dotnet-docker/blob/main/documentation/azurelinux.md), in the Mariner distribution family. `resolve.py` selects `mcr.microsoft.com/dotnet/aspnet:10.0-azurelinux3.0-distroless-extra` for .NET 10, checks the channel against the patch-specific manifest and records a digest pin in [stack.json](../src/Build/stack.json). The plain `10.0` tag resolves to a different image. The extra variant retains ICU and time-zone data. Builds reuse the recorded digest until the next explicit resolution. SDK, app runtime and one-shot provisioning helper manifests must include Linux amd64 and arm64.

The SDK stage runs the proofs and publishes the service. Only published output enters the distroless runtime. Apple Containers smoke tests and the local demo compile the dependency-free [runtime probe](../src/Tests/RuntimeProbe/Program.cs) with the repository SDK and locked restore. They mount only its DLL read-only and run it with the installed dotnet host. The probe checks PID 1 and its own credentials, caps, mount flags, process limits, write restrictions, ICU, time zones and absence of shell, SDK and package tools. Only the disposable smoke instance exercises scratch exhaustion. The demo also verifies read-only configuration and owner-only permissions. These checks do not certify a package vulnerability scan.

## Phase 3 human authentication

See [Google local setup](google-local-setup.md) for the private registration/configuration, trusted certificate, identity discovery and explicit owner binding. The full verification runner now includes the actual first-party OIDC/cookie handler with a test backchannel and real SQLite; it runs on both macOS and Apple Containers Linux ARM64. [Phase 3 evidence](phase-3-human-auth.md) records counts, image digest, real Google results and the completed live second-account privacy check. These deterministic proofs do not replace the real account gate. The unconfigured HTTP container smoke now expects private API rejection (400), readiness 503 and MCP 404.

## User Principal and local demo follow-up

Administrator configuration now accepts `Security.Administrator.UserPrincipal`. Completed validated Google enrollment durably pins issuer/subject in private `keys/administrator-binding.json`; preserve this file across recreation and exclude it from portable exports. Existing state without its required pin fails closed. See [Google setup](google-local-setup.md) and [persistent Apple demo instructions](local-demo.md).

## Azure Linux distroless verification

On Apple container 1.2.0 (Linux ARM64), `python3 src/Build/resolve.py` matched the ASP.NET 10.0 Azure Linux 3.0 distroless-extra channel to 10.0.16. The SDK 10.0.405 and image digests are in `src/Build/stack.json`. Host verification passed with `bash src/Build/verify.sh`.

`python3 src/Build/test-apple-containers.py` passed Linux proofs, HTTP and restart checks on image `sha256:0352d7a5682915ca6115990098c695795a1c90fa66eec41ae4dcbf966f897f82`. The probe confirmed UID/GID 1654, zero effective capabilities, read-only root, bounded scratch, ICU and time zones. NoNewPrivs and Seccomp both reported 0.

With `python3 src/Build/demo.py`, `build` and `verify-volume` passed SQLite concurrency and restart checks on disposable storage. The persistent HTTPS demo passed readiness and anonymous API rejection after `up --no-build --recreate` and `restart`. This run did not repeat Google consent or test Windows.

On 2026-12-30, from a dirty tree, the SDK 10.0.405 and runtime-deps 10.0.16 image digests changed with unchanged versions. `bash src/Build/build.sh` passed, and `python3 src/Build/test-apple-containers.py` passed on Apple container 1.2.0 (Linux ARM64) with image `sha256:6ce34ac0d02029c5f855500b904254a2566c25668e4e8d4e3d9c9ae329814d5d`. Effective UID/GID was 1654 with zero capabilities; NoNewPrivs and Seccomp reported 0. No scan or signature verification was performed.
