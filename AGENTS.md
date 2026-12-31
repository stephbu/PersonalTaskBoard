# Repository instructions

## Scope and sources of truth

These instructions apply throughout PersonalTaskBoard. Keep application/supporting source under `src/` and documentation under `docs/`. Preserve unrelated work. Follow the agreed requirements in `docs/spec.md`, `docs/oauth-contract.md`, `docs/operations.md` and `docs/container-disk-layout.md`; use `docs/implementation-plan.md` for milestone boundaries. Do not expand a task into later phases merely to satisfy a future deployment check.

## Communication — No Yapping

Keep updates and final responses brief and direct. Lead with the result or next action. Omit repeated plans, filler and unnecessary explanation; include only useful evidence, material limitations and required user actions. Expand when the user asks for detail.

## Tests

Use focused suites during development and full verification before handoff as described in [docs/test-strategy.md](docs/test-strategy.md). Keep new backend scenarios in the shared suite registry so the focused and full runners cover the same proofs.

## Delivery workflow

- Unless the user requests intermediate checkpoints, finish the intended phase slice before committing, pushing and refreshing the demo once.
- Review pre-existing and staged changes separately; commit only work covered by the request and preserve unrelated changes.
- Reuse verification results only when relevant inputs and coverage are unchanged; do not skip required gates. Record whether tests used a dirty tree, and verify that the deployed image corresponds to the pushed revision.

## Container security

### Build and supply chain

- Use trusted official base images. Use the supported .NET LTS stack recorded in `src/Build/stack.json`, which `src/Build/resolve.py` rechecks weekly; keep SDK, target framework and ASP.NET runtime coherent. Supply the digest-pinned image references from `src/Build/stack.json` to the Dockerfile. Do not replace these with independently floating tags or silently fall back to an unsupported SDK.
- Pin direct frontend dependencies and commit dependency lockfiles. Use locked NuGet restore and `npm ci`. Review dependency/advisory changes when updating; rebuild and verify patched artifacts rather than modifying a running container.
- Keep the production image minimal: use separate build/runtime stages and copy published output only. SDKs, source, package caches and test tooling belong in build stages. Add runtime packages only for an actual application requirement.
- Treat Dockerfiles, build hooks and dependency scripts as executable code. Inspect unfamiliar build inputs before running them. Build untrusted contributions without production credentials or sensitive host mounts; a VM boundary does not make arbitrary build code trusted.
- Keep the build context narrow. Use `src/Build/container_context.py` to stage the explicit source allowlist before invoking an engine; the Apple test runner does this automatically. Review `.dockerignore` alongside `.gitignore`: Git exclusions alone do not exclude container inputs. Exclude Git metadata, local SDKs, caches, credentials, certificates, database files and operational data. Existing rules are a starting point, not proof that newly added files are safe.
- Never put secrets in Dockerfile `ARG`/`ENV`, copied files, image layers, labels or build output. Deleting a secret in a later layer does not remove it from earlier layers. Use the builder's ephemeral secret facility when a build genuinely needs credentials, and ensure commands do not print or copy them into artifacts/caches.
- Record source revision, resolved dependency versions, base-image digests and verification evidence with release artifacts. Before release, inspect image contents, scan OS and application dependencies with available tooling, and record findings and remediation. Do not claim scanning, signing or provenance verification that was not performed. Verify signatures/provenance when supplied by the selected publisher/release process.

### Runtime isolation

- Run the application as a non-root numeric UID. Preserve `USER $APP_UID` in the .NET runtime image and verify the effective identity. Provision writable mounts for that UID/GID; do not fix permissions using world-writable directories or by running the service as root.
- Keep the root filesystem read-only. Provide writable mounts only where required and disposable scratch under `/tmp`; bound scratch/staging growth. Keep binaries under `/app` immutable.
- Start with no added Linux capabilities; drop all capabilities where the target runtime supports it and verify the app still works. Retain runtime sandbox defaults and use no-new-privileges/seccomp protections where supported. Do not assume Docker-specific security flags exist in Apple Containers.
- Do not enable privileged execution, host namespaces/networking, device passthrough, nested virtualization or broad host filesystem sharing for routine builds/tests. Avoid SSH-agent forwarding and never mount container-engine/control sockets into the application.
- Set explicit CPU/memory limits appropriate to the workload, and process/file limits where supported. Measure under load; a resource-limited container must still handle shutdown and storage safely.
- Treat container engine, VM kernel, builder and host OS updates as part of patching. VM isolation supplements application authorization and least privilege; it does not replace them.

### Files, mounts and secrets

- Follow `docs/container-disk-layout.md`: `/data/db` contains the database and SQLite sidecars; `/data/keys` is restricted durable security state; `/data/snapshots` and `/data/staging` have distinct completed/incomplete roles. Never expose `/data` as a static-file root.
- Mount only required host paths. Prefer dedicated named volumes or narrow directories over repository/home-directory mounts. Use read-only mounts for deployment secrets and `/certs`; never mount a user's home, `.ssh`, cloud credentials or unrelated repositories as a convenience.
- Keep signing/Data Protection keys persistent across normal recreation and separate from portable snapshots. Restrict secret file permissions and recipients. Environment variables may be visible in inspection/diagnostic output; prefer protected secret mounts or the deployment secret mechanism for sensitive values.
- Preserve application-only database ownership and one application instance. Verify SQLite locking, sidecars, permissions and durability on the actual volume/filesystem before declaring it supported. Container restart alone is not evidence of volume-loss recovery or correct concurrency.
- Snapshot exports must be logical and sanitized, never recursive volume copies or raw database backups presented as portable exports. Exclude credentials, active handles/tokens, keys and certificate/ACME private material. Test restore-generation invalidation and protect operator recovery of excluded security state separately.
- Keep certificate renewal helpers isolated: they receive only their challenge credentials/state; the application receives only required certificate access. A helper must not write application databases or binaries.

### Networking and authentication

- Publish only required ports. Bind local smoke-test host ports to `127.0.0.1`; do not silently widen them to all interfaces. Listening on `0.0.0.0` inside the container is separate from host port exposure. Native container IPs may also be host-reachable; port binding is not an authorization boundary.
- Use HTTPS for authenticated application use, including localhost. The Phase 0 disposable HTTP shell/health smoke test is not an authenticated deployment recipe. Do not disable TLS validation or weaken callback/issuer/resource checks to make a container test pass.
- Preserve real Google/OAuth boundaries and default-deny board permissions. Never introduce development login, first-user Admin, caller-supplied human authority or an OAuth-server library as a container convenience. Keep refresh issuance gated by the documented G4 evidence.
- Restrict ingress and egress using the deployment's supported controls. Allow only required dependencies; do not block Google identity or configured snapshot/telemetry destinations without accounting for their behavior. Keep management interfaces private.
- Make health responses minimal. Liveness must not depend on external identity, telemetry or backup services; readiness must reflect required initialization/storage/migration state. Do not make readiness green by bypassing unimplemented or failed checks.

### Logging and lifecycle

- Keep tokens, codes, cookies, secrets, session handles, card content and raw request bodies out of logs, traces, build output and diagnostic bundles. Review HTTP URL/query/header and database instrumentation for accidental collection. Use bounded telemetry buffers and low-cardinality metrics.
- Send application logs to stdout/stderr with bounded host retention. Keep immutable business history/audit in the transaction, separate from sampled operational telemetry.
- Handle termination cleanly; complete or roll back transactions and leave durable state recoverable. Preserve volume/key state during recreation. Never use blanket prune/delete commands against shared containers, images or volumes.
- Use uniquely named disposable test resources and remove only resources created by the task. Leave unrelated services alone. Do not stop the shared Apple builder or service merely to clean up an application smoke test.

## Container verification workflow

1. Read `docs/build-and-verification.md`. Use `bash src/Build/build.sh` for weekly official LTS rechecking and full local verification (`--refresh` before a release or for a security patch); `bash src/Build/verify.sh` reuses the recorded stack. Keep `.dotnet/`, dependency directories, image archives and generated outputs untracked.
2. On this Mac, prefer the installed Apple `container` CLI. Check `container --version` and `container system status`; initialize with `container system start --enable-kernel-install` if needed. Consult the installed CLI help before adding runtime-specific flags. Do not install a second engine when Apple Containers meets the task.
3. After frontend assets exist, run `python3 src/Build/test-apple-containers.py`. It builds the pinned Linux ARM64 image, runs the .NET proofs inside Linux, checks non-root/read-only execution, HTTP responses and stop/start behavior, and removes its temporary application container. The shared service/builder and image remain available.
4. For changes to mounts, permissions, security flags, networking or resource limits, verify the changed behavior on the target runtime. Inspect effective configuration/identity and use focused negative checks where relevant, such as denied writes outside writable mounts or inaccessible secrets. Do not infer capability dropping, TLS, persistence or authentication coverage from a basic smoke test.
5. Record commands, versions/digests, outcomes and material limitations in `docs/`. Distinguish host-only checks from Linux-container checks, startup/restart from durable persistence, and deterministic tests from real authenticated client evidence. If tooling blocks a check, report the concrete limitation; do not weaken security to obtain a passing result.

## Reference documentation

Use current official documentation when runtime behavior or supported flags are uncertain:

- [Apple container command reference](https://github.com/apple/container/blob/main/docs/command-reference.md)
- [Apple container runtime configuration](https://github.com/apple/container/blob/main/docs/runtime-configuration.md)
- [.NET container user configuration](https://learn.microsoft.com/dotnet/core/containers/publish-configuration#containeruser)
- [NIST Application Container Security Guide](https://csrc.nist.gov/pubs/sp/800/190/final)

These instructions describe required practice, not certification that every control is already implemented. Preserve the documented phase boundaries and report actual evidence.

<!-- squad:begin:codex (managed by Squad; do not edit between markers) -->
## Squad

This project uses Squad. To run the Squad coordinator in OpenAI Codex, use the `squad` custom agent defined in `.codex/agents/squad.toml` with the team defined in `.squad/team.md`. Shared state is served by the `squad_state` MCP server in `.codex/config.toml`.
<!-- squad:end:codex -->
