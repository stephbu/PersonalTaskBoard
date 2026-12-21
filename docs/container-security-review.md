# Container security review — 2026-12-16

Scope: the current Phase 0 build and Apple Containers smoke-test setup, checked against the root AGENTS.md. This review does not implement later authentication, SQLite, backup or release milestones. All changes remain uncommitted.

## AGENTS.md compliance check

| Area | Finding and disposition |
| --- | --- |
| Official coherent stack | Preserved .NET SDK 10.0.405 / ASP.NET 10.0.16 / net10.0 and digest-pinned Microsoft images from stack.json. |
| Runtime image size/scope | Multi-stage published-output-only runtime retained; no SDK, source tree or test runner copied into /app. Test checks absence of SDK, source file, Git metadata and mounted secrets. |
| Build context | Original denylist omitted .p12, database/sidecar and other local state patterns; whole-repository archiving could expose excluded files to the builder before filtering. Fixed with a source allowlist staged before invoking the engine, plus expanded .dockerignore defense. |
| Filesystem/identity | Non-root and read-only root were configured but insufficiently tested. Added checks of effective UID, denied /app and /etc writes, permitted scratch writes, and scratch exhaustion. |
| Capabilities | Original runtime retained defaults. Added --cap-drop ALL and checks that PID 1 inheritable/permitted/effective/bounding/ambient sets are all zero. |
| Resource bounds | Original test relied on defaults. Added explicit 2 CPUs, 512 MiB, nofile 1024, nproc 128, and 64 MiB tmpfs. Inspect verifies VM configuration; /proc/1/limits verifies process limits; a write beyond scratch capacity must fail. These are smoke-test budgets, not production load sizing. |
| Network/authentication | Retained one loopback-only published port, no host sockets, SSH forwarding or virtualization. Local HTTP serves only the Phase 0 shell/health; real authenticated deployment still requires HTTPS and the specified identity boundaries. |
| Lifecycle | Uniquely named disposable containers, cleanup even after partial creation, security/HTTP checks repeated after restart. Shared service/builder and unrelated resources preserved. |
| Provenance | Image labeled with current Git revision and explicit dirty-state indicator. This identifies uncommitted test builds without claiming signed release provenance. |
| Remaining controls | Runtime no-new-privileges/seccomp, OS vulnerability scanning, egress policy and future authenticated/persistent deployment checks are explicitly limited below. |

## Security fixes

- `src/Build/container_context.py` copies only required .NET source/project/lock files, root framework/solution files and approved Vite assets. It rejects source/asset symlinks, skips generated/private directories, excludes local secrets/data, and supplies a small context before the engine can archive anything. New required input types must be added deliberately.
- `src/Build/test_container_context.py` provides focused host regressions for excluded credential/data/generated files, source-link rejection and asset-link rejection.
- `.dockerignore` adds nested credential/certificate, SQLite/sidecar, generated/cache and local configuration exclusions. It supplements staging; it is not the sole confidentiality boundary.
- Dockerfile has a test-only context-audit target using the same COPY inputs as the application build. The test checks the engine-exported context for required files and absent harmless canaries. The final runtime stage remains the default target.
- `test-apple-containers.py` stages inputs in an ignored repository-local work directory, audits exported inputs, applies the hardening options above, checks effective kernel/runtime state and negative behavior, bypasses ambient HTTP proxies for local probes and refuses HTTP redirects.
- Build instructions now use staged contexts for both engines. The Apple SDK runs separately with read-only inputs and a private host package cache. Only validated output paths reach the image assembly context. SDKs, caches and Python bytecode remain ignored.

## Local verification

`bash src/Build/verify.sh` passed: locked Release build with **0 warnings/errors**, all eight operation-window proofs, OpenAPI/MCP/semantic baseline checks and negative compatibility checks, frontend type check/production build, host publish. Frontend install audit reported **0 vulnerabilities**. This is an npm dependency audit, not an OS-image vulnerability scan.

`python3 src/Build/test_container_context.py` passed all three regressions. These same regressions run at the start of the Apple Containers entry point.

## Apple Containers verification

`python3 src/Build/test-apple-containers.py` passed on Apple Containers **1.2.0**, macOS **26.5.2**, Linux ARM64. An uncached Linux solution build/proof/publish passed during the run sequence; final unchanged build layers were reused from cache. Final image: `personaltaskboard:phase0`, index `sha256:01daf958f28d3be2644151d59078a1107c94e0bcf5d6fa7a5dd0826f2cb31cd4`.

Before and after stop/start, verified:

- Effective UID **1654**, all five PID 1 capability sets **zero**.
- Read-only root, no writes to /app or /etc; scratch write succeeds.
- **2 CPUs / 512 MiB** configured, **nofile 1024 / nproc 128** in the application's limits.
- Actual scratch type **tmpfs**, capacity **65536 KiB**, attempted 65 MiB write fails and is cleaned up.
- Only loopback host port **5189 → 8080**; no host bind mounts or control sockets, no added capabilities, no SSH/virtualization.
- Frontend **200**, liveness **200**, readiness **503**, domain API and MCP **404**.

Test containers/canaries/staging directories were removed; shared service/builder and the resulting image remain. Git diff whitespace checks passed. .NET SDK binaries remain untracked.

## Runtime limitations and release gates

- Measured **NoNewPrivs=0**, **Seccomp=0**. Installed run/create CLI help provides no no-new-privileges or seccomp-profile option. Dropping capabilities does not supply either control. Preserve VM isolation/default path restrictions, and verify appropriate runtime/deployment controls before claiming these protections. [Apple runtime configuration](https://github.com/apple/container/blob/1.2.0/docs/runtime-configuration.md) documents its supported capability/path controls.
- No OS-image scanner (trivy/grype) was installed, so OS/base-image vulnerability scanning was not performed. Image signing, publisher provenance verification and a release SBOM pipeline are also not claimed. Complete the applicable supply-chain checks before release; a digest identifies content, not its security.
- No egress allowlist or production firewall policy was installed. Loopback publication does not itself prevent native container-IP access or outbound traffic. Choose and verify deployment-supported controls with real Google/backup/telemetry requirements when those integrations exist.
- TLS, Google/OAuth, durable SQLite/key-volume permissions, restore/snapshot sanitization, realistic resource sizing and WSL2 are later milestone checks. No authentication bypass or OAuth-server library was introduced.

## Tooling failures investigated

The host briefly had only 131–489 MiB free, and the engine reported archive/mount failures. Only this task's regenerable frontend node_modules was removed; lockfiles and compiled frontend assets were preserved. A targeted replacement of this task's application image reclaimed its failed local image/unpack state; the official pinned runtime baseline worked independently. The final app run succeeded after replacement. No blanket prune, volume deletion or shared-builder restart was used. npm ci recreates frontend dependencies on the next local verification.

System-temporary staging omitted nested source in this environment; repository-local ignored staging plus an exported-input assertion prevents a false passing build. Apple 1.2.0 local exports use an out.tar directory with a linux_arm64 prefix, and a generic tmpfs mount reports an empty source column; the test handles those observed formats. The explicit 64 MiB mount was verified after image recovery. At final check, host free space had recovered to about 8.7 GiB; disk capacity still merits operator attention.
