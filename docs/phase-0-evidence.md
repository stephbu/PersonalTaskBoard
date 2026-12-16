# Phase 0 evidence and handoff

Verified 2026-12-15 on macOS arm64, specification milestone 977e41b8df292d7358e3ea58ce8d5f507aa1dd2d. Phase 0 artifacts are implemented; Phase 1 has not started. Changes remain uncommitted for review.

## Workspace and LTS build

- Official release metadata selected .NET 10 LTS: SDK **10.0.405**, ASP.NET/runtime **10.0.16**, target **net10.0**. Exact Microsoft SDK/runtime manifest digests, source revision, SDK archive URLs and SHA-512 values are recorded in `src/Build/stack.json`. Resolver writes SDK/framework/image metadata as one coherent selection and excludes previews/EOL channels.
- Hash-verified SDK installed locally at `.dotnet/`; `.dotnet/dotnet --version` returned 10.0.405. `git check-ignore .dotnet/dotnet` succeeded; `git ls-files --cached -- .dotnet` returned no files. SDK binaries are not tracked. node_modules, bin/obj and generated host static assets are also ignored.
- `bash src/Build/verify.sh` passed: Release solution build **0 warnings, 0 errors**; locked restore; frontend type check/production build; static assets copied into host; host published to `/tmp/ptb-publish`.
- Frontend tested using Node **24.3.0**, npm **11.4.2**. Exact direct versions: React/React DOM 19.3.1, TypeScript 7.0.2, Vite 8.4.4, @types/react 19.3.4, @types/react-dom 19.3.0. Full resolution and integrity in package-lock.json. Final npm audit: **0 vulnerabilities** after compatible transitive fixes.
- Published-host loopback smoke: liveness 200 with `live`, readiness 503, frontend 200, `/api/v1/cards` and `/mcp` 404. No authentication bypass or private domain endpoints exist. Shell and health are intentionally public/minimal.
- `git diff --check` passed. No existing unrelated files were changed.

## Contract and operation-window proof

Executable .NET proof passed all eight cases: fresh context; restart with original key ring/deadline; retention decrease leaves issued deadline unchanged; restore generation invalidation; scope binding; tamper rejection; exact-deadline expiry without any result lookup (including after restart); retention increase cannot revive an old context. Operation identity includes the context fingerprint and nonce so a new context cannot extend the old identity. Signing keys remain deployment security material, excluded from snapshots.

OpenAPI/MCP/semantic baseline checks passed, including negative cases detecting newly required fields and changed ownership semantics. These are initial schema/semantic review gates, not evidence that adapters or clients exist. The initial drafts deliberately cover worker operations, revision-sensitive card metadata/rank and representative human-only recovery; subsequent implementation must expand them alongside real endpoints. Domain/state/transaction design reviewed against R3.4/R3.5: separate revisions, atomic current authorization/version/ownership/time reads and conditional writes, history/change/result commit, rollback and distinct contention all specified in phase-0-contract-design.md. Finish excludes cached lease/metadata/order preconditions and preserves current tags.

## Limits and next acceptance gate

Docker Engine is not installed. Follow-up verification used Apple Containers 1.2.0 on macOS 26.5.2 arm64 instead; see the container evidence below. The two-stage digest-parameterized Dockerfile consumes already verified frontend assets; both .NET image references come from stack.json. SQLite durable-volume/WSL2 persistence acceptance remains Phase 7. No operator identity, TLS or cloud credentials are required by Phase 0.

The Phase 0 transaction interface is the draft card-mutation seam, not a provider implementation. Durable result cleanup, key rollover, clock high-water enforcement, session claims, SQLite migrations, real authorization and OTel exporters are not implemented. Their specified invariants must be enforced when introduced. No real client sign-in/refresh or database concurrency proof is claimed. Refresh remains gated by G4.

Next task: **Phase 1 real-SQLite concurrency acceptance** through the production application/storage interface: independent connections/barriers; one-winner revision races; wrong-domain/generation/missing preconditions; rollback fault injection; concurrent identical/changed operation identities; expired identity after result purge; revision independence and journal numbering across restart. Persist original envelope deadlines and enforce clock floor and retention guarantees there. Do not proceed to Phase 2 until that gate passes.

## Apple Containers follow-up — 2026-12-15

Apple Containers CLI 1.2.0 was already installed under Homebrew; its service was not initialized. Started it with `container system start --enable-kernel-install`, which installed the required Linux kernel and started the API service. The shared Apple builder uses `ghcr.io/apple/container-builder-shim/builder:0.13.0`. Installation/runtime state lives outside this repository; no container tooling, kernels or image binaries are committed.

`python3 src/Build/test-apple-containers.py` passed using the same pinned Microsoft SDK/runtime digests and Linux ARM64. Dockerfile now performs locked restore, complete Release solution build, all eight operation-window proofs and host publish inside Linux. Build: **0 warnings, 0 errors**. Final tested image index: `sha256:382664508f502fe0e9a5556404368a85f1579449a4aca3cdb9f91d55d5fe28e4`, tag `personaltaskboard:phase0`.

Runtime checks passed on loopback port 5189: frontend 200, liveness 200, readiness 503, domain API/MCP 404; effective UID **1654**, read-only root filesystem and tmpfs /tmp. Stop/start repeated the same HTTP checks successfully. Initial connection resets occurred while port forwarding initialized; the probe retries bounded transient network errors. The test explicitly binds Kestrel to IPv4. The passing test container was stopped/deleted; only the image and shared service/builder remain.

Contract baseline/negative checks were rerun on the host and passed; those Python checks and frontend bundling are host steps, while .NET build/proof/publish and app runtime were exercised inside Apple Containers. No authentication, SQLite-volume persistence, TLS or WSL2 certification is claimed by this Phase 0 smoke test.

## Security follow-up — 2026-12-16

The current setup was checked against AGENTS.md, hardened, and retested successfully. See [container security review](container-security-review.md) for the findings, changes, effective runtime/negative checks, image digest, tooling recovery and remaining no-new-privileges/seccomp/scanning limitations. This supersedes the earlier smoke profile with capability dropping, explicit limits and audited staged contexts; it does not expand Phase 0 into authenticated or durable-storage acceptance.
