# Local Apple Containers demo

From the repository root:

```sh
python3 src/Build/demo.py up
```

Open https://localhost:7443. Prerequisites: Apple Containers running, the recorded local .NET SDK and npm, and private Google client/certificate configuration prepared using [Google local setup](google-local-setup.md). The script uses `data/local-settings.json` by default; `--config` selects another private configuration. Configure `Security.Administrator.UserPrincipal` with your Google email. SDKs, credentials and operational state stay excluded from Git and image build inputs.

For certificate setup on macOS, run `python3 src/Build/local-tls.py prepare`, then `python3 src/Build/local-tls.py trust` and confirm after reviewing the fingerprint. After the demo starts, `python3 src/Build/local-tls.py probe` verifies its actual HTTPS certificate against the configured file. Pass `--config /absolute/path/to/settings.json` to these commands when the demo uses a different configuration. Preparation never replaces existing certificates or keys; trust is an explicit user-Keychain change.

On 2026-12-27, `bash src/Build/test.sh local-tls` passed 11 isolated checks on macOS with Python 3.12.3, OpenSSL 3.1.0 and Node 24.3.0. They include verified TLS rejection of a different certificate and Node trust using a temporary public certificate. Keychain and VS Code operations were mocked; no trust entry was added and a live VS Code OAuth exchange was not tested. `local-tls.py probe` verified the existing demo's configured certificate, and `demo.py status` reported ready. The demo was not recreated.

The separate `python3 src/Build/test-apple-containers.py` Linux ARM64 proof and hardened smoke/restart passed on Apple Containers 1.2.0 using the pinned stack, with dirty-worktree image `sha256:98901ec259d3e5d73f8456fe9e94a69c861196c12d07dc56bdb67b7fa399aeb9`. PID 1 reported UID/GID 1654, zero effective capabilities, NoNewPrivs 0 and Seccomp 0. The host TLS helper and Keychain changes are not covered by that Linux smoke test.

## Distroless runtime

After upgrading an existing demo, run `python3 src/Build/demo.py up --recreate` once to replace its image and mount configuration. The app runs on the [Azure Linux distroless ASP.NET image](build-and-verification.md#azure-linux-distroless). Use `demo.py check` for runtime checks. There is no interactive shell inside the app container.

The one-shot volume helper uses the separately pinned `provisionImage` and exits before startup. The local demo mounts a single compiled verification assembly from `work/runtime-probes/<digest>` read-only at `/probe`. Keep that directory until the demo is removed or recreated. The assembly checks permissions without reading credential contents. The production image contains neither the helper nor the verification assembly.

## Lifecycle

```sh
python3 src/Build/demo.py up --no-build
python3 src/Build/demo.py up --no-build --recreate
python3 src/Build/demo.py restart
python3 src/Build/demo.py status
python3 src/Build/demo.py check
python3 src/Build/demo.py verify-volume
python3 src/Build/demo.py stop
python3 src/Build/demo.py down
```

`up` builds the locked frontend, separate proof image and minimal runtime image using recorded official base-image digests. The [disposable SDK](build-and-verification.md) compiles both targets in one run. Only the dependency caches persist under `work/cache/`. The runtime probe still uses the local SDK. `--no-build` reuses the images. `--recreate` replaces only this repository's labeled demo container. Stop/down preserve both named volumes. No blanket pruning or automatic persistent-volume deletion occurs. Stop any native listener using port 7443 first.

The default container is `personaltaskboard-demo`. Its data volume persists database and private security keys; its separate private volume holds protected Google and HTTPS files, mounted read-only. Provisioning copies only the required credentials and an existing matching verified administrator pin. It never copies the source database, token grants or Data Protection keys. Without an existing pin, complete the configured principal's real Google sign-in, then restart once to activate initial enrollment. See [identity enrollment](google-local-setup.md) for the Gmail/Google-hosted authority requirement.

## Isolation and verification

The application runs as UID/GID 1654, with zero capabilities, a read-only root, 64 MiB scratch, two CPUs, 512 MiB memory and bounded process/file limits. Only 127.0.0.1:7443 is published. The container listener uses 0.0.0.0 internally while issuer, callback and HTTPS identity remain https://localhost:7443. A short-lived provisioning helper has only required ownership capabilities; the application never runs as root. Private staging lives under ignored `data/demo/` with owner-only permissions.

`check` validates HTTPS with the configured certificate trust and hostname, frontend HTML, liveness, readiness, unauthenticated API denial, effective UID/capabilities, publication, file modes and denied writes. `verify-volume` runs the real SQLite locking/concurrency/restart proof in a separate test image built on the same distroless ASP.NET base on a uniquely named disposable ext4 volume, then removes only that proof volume. It never mounts demo data or credentials into the test image.

On 2026-12-26, the owner authorized replacing the old schema-4 demo database with a fresh schema-5 database. The demo's named volumes, keys and private configuration were retained, but its boards and OAuth registrations were discarded. The rebuilt demo passed `demo.py check`; this was a reset, not a migration or persistence-recovery proof.

On 2026-12-27, the owner requested another rebuild and data reset. The frontend build, container-context tests and Linux ARM64 backend proofs passed using `npm run build --prefix src/Kanban.Web`, `python3 src/Build/test_container_context.py` and the `apple_build.build_images` helper. After stopping the demo, the existing database was removed and `python3 src/Build/demo.py up --no-build --recreate` started a fresh database on image `sha256:cac5dd33991800e6b82e15024b3163ec49e3726aa075394923a545a2ee149208`. Old boards and OAuth registrations were discarded; security keys, private configuration and the certificate were retained. Startup/runtime checks, `demo.py status` and `local-tls.py probe` passed. This does not establish a fresh Google or VS Code OAuth login or persistence recovery.

On 2026-12-28, with owner approval, the stopped demo's schema-5 database and SQLite sidecars were removed and a fresh schema-6 database was created. Boards, accounts and agent registrations were discarded; both volumes, the administrator binding, security keys and TLS certificate were retained. The demo runs image `sha256:45e8fedcab22bf19ef6790c0c87aa9783329b1afa5cdb24384366726005c6d83`, built from clean pushed revision `a8f08c0c5b4588048f26c522cfcfcea3104eef72e51241a83f9fee97399c082e`; the running container's image digest matches. `demo.py up --no-build --recreate`, `demo.py status` and `local-tls.py probe` passed trusted HTTPS, readiness and runtime isolation checks. Fresh sign-in, agent reconnection and durable-volume recovery were not tested.

On 2026-12-29, `python3 src/Build/demo.py up --recreate` rebuilt and refreshed the demo from clean pushed revision `b2faf049c4555d9827d4863ed4862a4e52f52d0b7a956eaa52ae6c519690ea40`, preserving its volumes. The running image digest matches `sha256:a6cf2a2890c5db96e733dfe36459fbef9cae3813dcb3e0ea0e1ce4aca66d8efd`; its image labels identify that revision and a clean source tree. Runtime checks, readiness and `local-tls.py probe` passed. The existing MCP connection listed its board and states and started and ended a disposable worker session without claiming cards. Client refresh and durable-volume recovery were not tested.

Later, on a human-created disposable board, the existing MCP connection could read states and cards and start and end workers. Creation in the intended allowed destination returned `permission_denied`, including after reauthentication. A read-only query inside the running demo found that the active connection had `kanban.read` only and a Reader delegation ceiling, despite the agent's Contributor board grant. The initial bearer challenge advertises `kanban.read`; the reason the client did not request write is not established. The saved claim-source and destination settings for this board were both all, not selected. No credentials, hashes, handles or card content were read by the diagnostic. No card was claimed or created. Live allowed-write and restricted-source/destination acceptance remain blocked; client refresh and durable-volume recovery remain untested.

After the scope fix on 2026-12-29, the demo was rebuilt from clean pushed revision `9bb651f81630ab8b866d50892686a7804429aec56e68033237fe842ba0a3439a`, preserving its volumes. Its running image matched digest `sha256:aa7f747485a78b3f6263c3f976670fa6521a39402b16c08fec7d286726a5a766`. Readiness, runtime checks, trusted TLS and the live read/write Bearer challenge passed. A read-only metadata query after sign-in found active read-only and read/write authorizations with Reader and Contributor ceilings respectively. A subsequent MCP write was denied; the authorization used by that tool call was not identified. No card was changed and the disposable worker was ended. Live write acceptance, narrowed-token client interoperability, refresh and volume recovery remain unverified.

On a later retry that day, the authenticated Copilot CLI connection successfully created a disposable card in the Test board's Doing state and ended its worker session. The card remains on the disposable board. This confirms a live permitted write, not restricted-state enforcement, narrowed Reader-token interoperability, refresh or volume recovery.

Later on 2026-12-27, the frontend, context checks and Linux ARM64 backend proofs passed again, and `demo.py up --no-build --recreate` replaced the demo with image `sha256:b89d52ad41c329d60c9e685a2ee46614495aabc6b90cd650ce1c369c5cb9e901` while retaining its volumes. Runtime checks, readiness and `local-tls.py probe` passed; the HTTPS-served frontend includes the new VS Code callback default. No live VS Code OAuth test was performed.

After the client-deletion changes, the frontend build, context checks and Linux ARM64 proofs passed. `demo.py up --no-build --recreate` replaced the demo while retaining its data and private volumes. The dirty worktree was based on revision `7264c9710a956d84dd90f1f8db28a1d1df53fb6552035c654e85dbf41653e94e`; the demo image digest was `sha256:b5821bf970b324fdbca6a6f972026c0a005bf0656696bd847f7306eea87f3190`. Apple Containers 1.2.0 used the pinned SDK 10.0.405 and ASP.NET 10.0.16 images in `src/Build/stack.json`. `demo.py check`, `demo.py status` and `local-tls.py probe` passed; the HTTPS-served frontend contains the new client-deletion and service-account controls. PID 1 used UID/GID 1654 with zero capabilities; NoNewPrivs and Seccomp reported 0. No live client deletion, VS Code authentication or durable-volume recovery was tested.

On 2026-12-27, with owner approval, the demo was recreated on the same image with a separate localhost certificate trusted in the user Keychain. Its data and private volumes and original certificate were retained. `demo.py check`, `demo.py status` and `local-tls.py probe` passed; the installed VS Code Electron runtime reached the token endpoint over verified TLS. This is not a completed OAuth sign-in or durable-volume recovery test. See [Copilot agent setup](copilot-agent-setup.md#troubleshooting-localhost-tls).

Later that day, the self-signed replacement was found insufficient for Chromium. With owner approval, the demo was recreated on the same image with a localhost-constrained CA-signed certificate; its volumes and prior certificates were preserved. Chromium verified OAuth discovery, the installed VS Code Electron runtime verified the token endpoint, and `local-tls.py probe` and demo readiness passed. Neither a complete OAuth login nor volume-loss recovery was tested.

After the Reader token-lifetime observation on 2026-12-29, `python3 src/Build/demo.py up --recreate` rebuilt the demo from clean pushed revision `b810644716dc44ded4df2aa45bf2eca81405837e6e75d8c594e3579680fcd38a` on Apple Containers 1.2.0, retaining its volumes. The running image and built image both had digest `sha256:33b2629989ccb4c1e1ff1ccaefe179d79fe18bb4a5978e4d3ed5dc0de9ab0e12`; image labels identify the revision and clean tree. The build ran locked frontend installation, frontend build and Linux ARM64 backend proofs. `demo.py status`, `demo.py check` and `local-tls.py probe` passed readiness, runtime isolation and trusted HTTPS checks. PID 1 reported UID/GID 1654, zero capabilities, NoNewPrivs 0 and Seccomp 0. This recreation does not establish durable-volume recovery.

For the Phase 5 acceptance slice on 2026-12-29, `python3 src/Build/demo.py up --recreate` refreshed the demo once from clean pushed revision `987d0f221b34250682fdce92547030b3048cf7966c3b0e92d2a2f9197ebfee9b`. Its build ran locked frontend installation/build and all 40 Linux backend suites. Both volumes, the database, keys and private configuration were preserved. The running image matched the built digest `sha256:7ac69867a2eb86184c8d3f2b9decf58573436b78058a07ff86a106f459f4e11f`; labels identify the revision and a clean tree. Startup/runtime checks, readiness, anonymous API denial and `local-tls.py probe` passed. PID 1 used UID/GID 1654 and zero capabilities; NoNewPrivs and Seccomp reported 0. The [remaining Phase 5 live checks](phase-5-acceptance.md#required-owner-checks) were not performed; this recreation is not durable-volume recovery. The subsequent receipt changes documentation only.

Verified on Apple Containers: hardened HTTPS demo startup; real Google Administrator setup; board and authenticated cookie surviving image recreation; actual named-volume SQLite proof. The earlier pre-distroless runtime image manifest was `sha256:ef9b7d089ceb30fca78bc400d48e76822538676d7ec4427dfc8e5ff46cc6e768`. Static assets are staged as readable public inputs while private source credentials remain untouched. This is local demo evidence, not a production deployment certification.

References: [Apple volumes](https://github.com/apple/container/blob/main/docs/volumes.md), [Apple command reference](https://github.com/apple/container/blob/main/docs/command-reference.md), [Google identity authority](https://developers.google.com/identity/gsi/web/guides/verify-google-id-token).
