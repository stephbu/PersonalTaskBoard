# Copilot agent setup

System settings > My agents > Connect AI Agent offers one shared Copilot CLI and VS Code registration. A signed-in user selects explicit boards and roles, bounded by their own access. Reader is the default when selecting a board. Each registration is private to its configuring user.

The Users and Service accounts sections are available only to installation administrators. Legacy agent administration is not exposed in System settings.

The shared setup registers `http://127.0.0.1:33418/` with varying ports enabled and the exact Microsoft-hosted callback `https://vscode.dev/redirect`. The observed Copilot CLI callback uses the same loopback host and path with a varying port. [VS Code's loopback server](https://github.com/microsoft/vscode/blob/main/src/vs/workbench/api/node/loopbackServer.ts) uses that host and path and falls back to another port if needed; a VS Code authorization request also used the hosted callback. The registered host and path remain fixed. Changing the callback or port setting may prevent one or both clients from connecting. Existing registrations are not changed: a default VS Code registration already has both callbacks, but older or customized registrations may not. Create a shared registration when needed.

After registration, merge the generated `mcpServers` entry into the native Copilot configuration at `$COPILOT_HOME/mcp-config.json` (or `~/.copilot/mcp-config.json`). This is the portable Copilot format for CLI and the Copilot harness in VS Code, not the editor-managed `.vscode/mcp.json` `servers` format. The readable server key can be changed to avoid a collision; the `oauthClientId` must remain unchanged. Authenticate as the configuring user. The selected permissions are authorized during setup, so there is no separate approval screen. Do not put credentials in the configuration.

New agent names include Personal Task Board and the selected client by default; the generated connection key follows the agent name. You can change either name. Existing registrations and configuration are not renamed.

System settings shows a user's active and disabled private registrations. Disabling a client revokes its connections across boards; re-enabling requires a new sign-in. The client ID and configuration are not credentials. Sharing a registration does not imply shared credentials or certify refresh behavior.

Expand an agent under **My agents** and choose **Edit board access** to change its boards or roles. Saving a change revokes its existing connections and pending authorizations; sign in again to connect with the updated access. Saving an unchanged selection does not revoke connections. The owner's own access reductions still apply immediately.

Each board role covers all its current and future states. Existing state restrictions no longer apply to humans or agents. An agent remains bounded by the owner's current board role, its own grant and the connection's board/role ceiling.

The MCP sign-in challenge requests both read and write scopes. A Reader-only agent receives read scope; write scope is issued only when requested and at least one authorized board has Contributor access. Each board's role still applies, and human Admin authority is never delegated. Client handling of narrowed tokens and refresh must be verified separately.

The board-role transition changes the MCP endpoint to `https://localhost:7443/mcp/v3` and the human API to `/api/v2`. Update the generated server configuration in each client and sign in again; workload clients must request a new access token. Existing client registrations remain, but older access tokens, delegated authorizations and pending consent reviews do not authorize the new policy. The old endpoints are not served in parallel.

Choose **Delete client** to permanently remove a private registration. Only its owner can delete it. Deletion invalidates its connections and credentials, removes its board grants, and retires its identity. Activity history and live claims remain; claims expire normally or can be recovered by an administrator. A deleted client ID cannot be reused.

Administrators can delete an individual confidential client under **Service accounts**. This invalidates that client's connections and credentials without deleting its service-account identity, other clients, board grants, history or live claims.

The earlier Copilot CLI flow requested `kanban.read`, authenticated and read a board, its columns and a card. On 2026-12-27, the owner reported successful VS Code authentication and a board-list result after the local CA setup. Processing and refresh behavior require separate evidence for each client. See the [OAuth contract](oauth-contract.md) and [implementation plan](implementation-plan.md). Configuration format references: [VS Code](https://code.visualstudio.com/docs/agents/reference/mcp-configuration) and [Copilot CLI](https://docs.github.com/en/copilot/how-tos/copilot-cli/customize-copilot/add-mcp-servers).

On 2026-12-29, Copilot CLI 1.0.129 reauthenticated against MCP v3 on the demo built from clean revision `a8bf513ac084e985d0dcba0a4504e95708b73af597fec5fbddefd243981cd370`, image `sha256:d155d2f4a453ae87eae38dc993161ba65ad15e22a418e172e57d6a02ad4e2639`. A Contributor listed boards and states, created and reread a disposable Test-board card, and ended its worker. A separate Reader-only registration listed only its granted Test board, read its states and a card, and received `permission_denied` when creating a card with an active worker; that worker was ended. These results do not independently distinguish the role check from the narrowed OAuth scope, or establish claim/finish, refresh interoperability, other clients, or durable-volume recovery.

Later that day, the Reader connection successfully listed its granted board without another interactive sign-in, after an observation from 19:42:12 to 20:43:17 UTC, exceeding the demo's configured 60-minute access-token lifetime. This demonstrates continued access after the wait, but token rotation was not independently observed. It does not establish lost-response recovery, simultaneous refresh handling, shared-store behavior or the full per-client refresh gate.

Current builds initialize schema 6 and can reopen existing schema-6 databases without a schema migration. Legacy state-selection records remain stored but are ignored by this version. Existing schema-4 and schema-5 data is not migrated. The general Phase 6 snapshot and upgrade safeguards remain in scope for future upgrades. Do not roll back to an older binary without addressing its different permission and token semantics.

## Troubleshooting localhost TLS

A VS Code OAuth token exchange reported `TypeError: fetch failed`; that message alone does not establish the cause. On the demo host, curl trusted the localhost certificate, but Node 24.3.0 rejected it with `DEPTH_ZERO_SELF_SIGNED_CERT`, including with `--use-system-ca`. Supplying the demo's **public** certificate via `NODE_EXTRA_CA_CERTS` made Node HTTPS discovery succeed without disabling certificate validation.

On 2026-12-27, VS Code's OAuth provider again reported `fetch failed` while exchanging the authorization code, despite inheriting the configured public certificate. The installed VS Code Electron 43.8.13 runtime rejected the existing self-signed certificate with `UNABLE_TO_VERIFY_LEAF_SIGNATURE`; an isolated test traced this to its critical key-usage extension. With the owner's approval, a separate localhost certificate was created and trusted for SSL in the macOS user Keychain, the private demo settings were updated, and the demo was recreated with its volumes and original certificate retained. The Electron runtime then reached the token endpoint over verified TLS; an intentionally unauthenticated request returned 401. Demo readiness and `local-tls.py probe` passed. A complete VS Code OAuth sign-in has not yet been verified.

That self-signed replacement still failed discovery in VS Code's network process with `ERR_CERT_AUTHORITY_INVALID`. With the owner's approval, a separate CA and signed localhost certificate replaced it for the demo. The CA's critical name constraints permit localhost DNS names and loopback IPs; its signing key stays in an owner-only host directory and is not mounted into the container. Its public certificate was added to the user Keychain with SSL trust. The superseded task-created CA was removed from the Keychain. OpenSSL rejected test certificates for a nonlocal DNS name and IP. With TLS verification enabled, Chromium reached OAuth discovery (200), and VS Code's Electron runtime reached the token endpoint (401 for an intentionally unauthenticated request). The demo was recreated with its volumes retained. This does not yet verify an actual VS Code sign-in.

To test whether VS Code has the same trust issue, prepare the certificate as described in [local setup](google-local-setup.md), fully quit VS Code, and run:

```sh
python3 src/Build/local-tls.py probe
python3 src/Build/local-tls.py vscode
```

The launcher supplies the configured **public** trust certificate to the new `code` process via `NODE_EXTRA_CA_CERTS`; it refuses to overwrite an existing value. For a CA-signed certificate, the private settings select that CA via `LocalTls.CertificateAuthority`. The helper validates the chain and hostname but deliberately refuses to install CA trust automatically: review the CA's scope and private-key protection before explicitly trusting it. It does not bypass validation. Pass `--config /absolute/path/to/settings.json` for a non-default configuration. If `code` is unavailable, install it with VS Code's **Shell Command: Install 'code' command in PATH**. Restart the MCP server and retry sign-in. This launch method has not yet been verified for a complete VS Code OAuth exchange, and a running VS Code instance may not inherit the new environment. If it still fails, inspect the detailed error without sharing authorization codes, tokens, cookies or full callback URLs.

## Verification

On 2026-12-23, with uncommitted changes:

- Host verification passed the steps in `src/Build/verify.sh` using existing frontend dependencies, without rerunning `npm ci`: contract checks, `node --test src/Tests/Web/*.test.mjs`, `npm run build --prefix src/Kanban.Web`, the full backend proofs and publish via `sh src/Build/dotnet-build.sh /tmp/ptb-publish`, suite-runner tests and the human OpenAPI runtime proof. Source-control queries were disabled for the SHA-256 checkout.
- `node --test src/Tests/Web/agentSetup.browser.cjs`, with the session's Playwright and Chromium paths, passed synthetic browser checks for Codex and both Copilot profiles, including callback rejection, unchanged retry, reopening, clipboard fallback and narrow-screen layout.
- Apple Containers 1.2.0: `python3 src/Build/test-apple-containers.py` passed Linux ARM64 proofs and runtime smoke checks with image digest `sha256:c85846a097dfd68aa5c833dcc9616853c38a3e452faa42f37c681c67579bf0f6`. The runtime reported UID/GID 1654, zero capabilities, NoNewPrivs 0 and Seccomp 0.

None of these checks establishes live Copilot authentication, durable-volume recovery or refresh compatibility.

On 2026-12-24, the local demo was rebuilt from the uncommitted worktree using `npm run build --prefix src/Kanban.Web`, `python3 src/Build/test_container_context.py` and `apple_build.build_images`, then recreated with `python3 src/Build/demo.py up --no-build --recreate`. Apple Containers 1.2.0 reported the runtime image manifest `sha256:52ca9d2c64de350989742763383089bd026911fc84f88075428ff48e4d9ab70b`; HTTPS, readiness and runtime checks passed. The existing named volumes were retained. This does not verify a Copilot client.

On 2026-12-24, the later private-agent worktree was verified without changing that demo:

- The host verification steps passed with existing frontend dependencies: contract and web tests, production build, backend proofs and publish, proof-runner tests and the live human OpenAPI check. Focused Chromium agent and people tests passed. Node was 24.3.0, npm 11.4.2 and .NET SDK 10.0.405. `npm ci` was not rerun because dependency manifests were unchanged.
- After the final authorization change, `bash src/Build/test.sh backend oauth-http-mcp oauth-http-mcp-refresh` passed. It covers owner isolation, board ceilings, no-access denial, immediate owner-access reductions and revocation.
- `python3 src/Build/test-apple-containers.py` passed fresh-schema Linux ARM64 proofs, context checks and unconfigured runtime smoke/restart on Apple Containers 1.2.0, image `sha256:cd3639c2d53f2040b8d6f3baf05796660788eafe719eab012ef0bfbaaa917dd4`. PID 1 used UID/GID 1654 with zero capabilities; NoNewPrivs and Seccomp reported 0.
- `python3 src/Build/demo.py check` confirmed the unchanged schema-4 demo remained ready. This is not a schema migration, durable-volume recovery test or live test of the new private-agent authorization. VS Code authentication, live writes and refresh remain unverified.

On 2026-12-26, the owner authorized disposal of the demo database. The schema-4 database and SQLite sidecars were removed while the demo was stopped; the named volumes, administrator binding, Data Protection keys and private configuration were retained. A fresh schema-5 demo was started from image `sha256:a51af3e2dd4f61ffd0122a77e1d99d450285ded9f588211ee5df7fc0729a4415`. `demo.py check` passed trusted HTTPS, readiness and runtime isolation checks. Existing boards, agent registrations and OAuth grants were discarded; this was not a migration or a live test of the new agent flow.

Later on 2026-12-26, with uncommitted access-editing and icon changes:

- Host verification passed contract checks, web tests and production build, all backend proofs and publish, proof-runner tests and the human OpenAPI runtime check. The seven focused Chromium agent, people and editing tests passed. Node was 24.3.0, npm 11.4.2 and .NET SDK 10.0.405; existing frontend dependencies were reused.
- The OAuth HTTP/MCP proofs covered owner isolation, role ceilings, stale revisions, unchanged edits, exact replay, invalid and empty selections, audit privacy, connection and pending-authorization revocation, and fresh authorization after expansion.
- `python3 src/Build/test-apple-containers.py` passed Linux ARM64 proofs and unconfigured runtime smoke/restart on Apple Containers 1.2.0, image `sha256:7b0d9c041d54a23d94e24e638c56bb57bf59725712b29338e0f6ad6504a3a07b`. PID 1 used UID/GID 1654 with zero capabilities; NoNewPrivs and Seccomp reported 0.
- The existing demo remained ready but was not rebuilt with these later changes. These checks do not establish live VS Code authentication, live access editing or refresh compatibility.

On 2026-12-27, the frontend build and focused Chromium agent and Users tests passed after removing the legacy-agent settings section. `bash src/Build/test.sh backend oauth-http-mcp` and `bash src/Build/test.sh backend invitations` passed; the latter verifies non-Admin denial for user-directory and account-status operations. These are host tests; the running demo was not rebuilt.

Later on 2026-12-27, `npm run build --prefix src/Kanban.Web` and the Chromium agent setup proof passed for the VS Code callback default, varying-port default, retry and explicit override. The demo was not rebuilt, and live VS Code OAuth remains unverified.

After a VS Code authorization request used the hosted callback, the setup was changed to register both callbacks for new agents. The frontend build and Chromium setup proof passed, including rejection of an incomplete registration response and unchanged retry. `bash src/Build/test.sh backend oauth-http-mcp` passed a simulated authorization and code exchange for the hosted callback, dynamic loopback, and rejection of a different hosted path. Container-context checks and Linux ARM64 proofs passed, and the demo was recreated with its volumes retained on image `sha256:cfabc32841c457783b15a6b31c3bbeb25e2505d4503122378e0ec03e961eebc5`. Readiness, runtime checks and the configured HTTPS certificate passed; live VS Code authorization with the new registration remains unverified.

With later uncommitted client-deletion and control-layout changes:

- `bash src/Build/test.sh backend oauth-client-deletion oauth-http-mcp` and `bash src/Build/test.sh contracts` passed on the host. The deletion proofs cover authorization, replay, stale revisions, transactional rollback, retained claims, client isolation, ID reuse and identity retirement across a generation change.
- The frontend build and focused Chromium agent and people tests passed, including deletion, retry, administrator visibility and narrow-screen layout.
- `python3 src/Build/test-apple-containers.py` passed Linux ARM64 proofs and unconfigured runtime smoke/restart on Apple Containers 1.2.0. The dirty worktree was based on revision `7264c9710a956d84dd90f1f8db28a1d1df53fb6552035c654e85dbf41653e94e`; the tested image digest was `sha256:488053838acb779d98b656814c4f2ab83ca2e140e501af349ba66046d824af1a`. The pinned SDK 10.0.405 and ASP.NET 10.0.16 image references are in `src/Build/stack.json`. PID 1 used UID/GID 1654 with zero capabilities; NoNewPrivs and Seccomp reported 0.

The running demo was not rebuilt with these changes. These checks do not establish live deletion, VS Code authentication or durable-volume recovery.

On 2026-12-27, the frontend build and focused Chromium agent setup test passed after changing the default connection names. `python3 src/Build/test-apple-containers.py` passed Linux ARM64 proofs and unconfigured runtime smoke/restart on Apple Containers 1.2.0, using the SDK 10.0.405 and ASP.NET 10.0.16 pins in `src/Build/stack.json`. The dirty worktree was based on revision `7264c9710a956d84dd90f1f8db28a1d1df53fb6552035c654e85dbf41653e94e`; the tested image digest was `sha256:555c40e5060ba684d47f95071b5061fe33596737111ffb4cdb7b009b5f19399d`. PID 1 used UID/GID 1654 with zero capabilities; NoNewPrivs and Seccomp reported 0. The demo remained ready but was not rebuilt with the new names.

Later on 2026-12-27, the shared Copilot setup passed the focused Chromium test and OAuth HTTP proofs for dynamic loopback and exact hosted callbacks. Full host verification passed using existing frontend dependencies, without rerunning `npm ci`; the working tree was dirty. Apple Containers 1.2.0 passed Linux ARM64 proofs and unconfigured smoke/restart on image `sha256:c3739bf7201b5242e2f7954471558711c22718e2722d6dcf9099cdc70df65610`, with the SDK and runtime pins in `src/Build/stack.json`. PID 1 reported UID/GID 1654, zero capabilities, NoNewPrivs 0 and Seccomp 0. The demo was recreated with existing volumes on image `sha256:26fb90c34c73413bf1f61d8bbc7b53c4d4591bec56fe9ad0508ef5340a68c39c`; readiness, trusted HTTPS and the unified option in its served frontend were verified. This is not a live two-client test of the new registration or refresh behavior.
