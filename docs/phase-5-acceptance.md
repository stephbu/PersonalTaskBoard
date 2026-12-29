# Phase 5 acceptance

Phase 5 is **awaiting live acceptance**, not complete. The remaining work is separated below into repeatable automated proofs and checks requiring the owner's real identities, clients or target touchscreen. No Phase 6 snapshot, migration or volume-loss-recovery claim follows from these results.

## Automated coverage

| Exit criterion | Proof and boundary |
| --- | --- |
| Board/card operations, conditional writes and permission failures | `human-contract` compares all 57 registered HTTP v2 method/path pairs with OpenAPI and validates sampled actual JSON responses against their referenced response schemas. It exercises create/edit/tags/rank/move/delete/restore, revision conflicts, stale pagination, settings, directories and both human board roles. These response-shape assertions cover the schema vocabulary used by the tested responses, not every request/response or full OpenAPI conformance. |
| Shared HTTP/MCP outcomes | `oauth-http-mcp` and `oauth-http-mcp-refresh` exercise the actual SDK transport, search identity/content equivalence, identical attributed history entries, claim/renew/finish and denial of private data and human-only operations. They use a test Google backchannel, not live client applications. |
| Done, reopening and cursor reconciliation | `phase-five-acceptance` proves Done claim rejection, agent reopening denial, human Contributor reopening and subsequent worker claiming. Real SQLite tests invalidate both column and search cursors after rank/move/delete; restarting traversal yields all eligible cards exactly once. |
| Inactivity and configuration | `search` and `behavior-settings` use controlled time and SQLite for the exact hide boundary, hidden counts/direct reads, disabled global/board policies, metadata reactivation, settings inheritance/revisions and non-mutating reads. The browser fixture covers global defaults, board overrides, disablement, reset and uncertain/expired retries. |
| Column removal, claims and immutable history | `states`, the SQLite suites and worker suites cover claim/removal races, atomic migration, deleted references, immutable history, stable history pages and denied deleted history. `human-contract` additionally checks direct HTTP deleted-history/view denial for both Reader and Contributor sessions. |
| Human membership and identity administration | `invitations` uses the actual OIDC/cookie handlers with fixture identities and SQLite: wrong/unverified email denial, single redemption, replay, expiry, competing subjects, cancellation, immediate membership removal, account disable and old-cookie rejection after re-enable. `people` exercises the current UI and keeps invitation fragments out of request URLs. |
| Private agents and workload clients | OAuth suites cover owner isolation, role ceilings, callback validation, no-op versus changed access, revocation, confidential credentials and human-only denial. `agentSetup` exercises current board-role UI, clipboard denial, exact retries and both Copilot callback types. |
| Touch and safe rendering | `boardAcceptance` drives the production bundle at 1920 × 720 with touch enabled: create/edit/tags, priority buttons, state movement, filter/hidden Done, paged worker history and delete/restore confirmations. Fixture text stays inert and unsafe reference schemes are omitted. Composer controls meet 44 × 44 CSS pixels. |
| Keyboard and reduced height | `boardAcceptance` checks initial focus, modal background isolation, Escape confirmation and focus restoration at 320 px width, then reduces viewport height to 320 px with the draft intact and save reachable. This simulates reduced space; it does not exercise a physical on-screen keyboard or browser chrome. |
| Polling, stale saves and disconnects | `editPolling` checks default/device intervals, preserved selection/scroll/drafts, explicit conflict reconciliation, no automatic offline mutations and rechecked ownership. Its v2 downgrade regression ensures an uncertain card save cannot be resent after the user becomes a Reader. |

The downgrade regression failed before the fix with one visible **Retry original save** button after Reader permissions arrived. The guard still matched `/api/v1/cards`; it now matches the active `/api/v2/cards` family. This changes client behavior; server authorization was already enforced. The agent fixture also now waits for refreshed client actions before counting them.

## Reproduce

From the repository root:

```sh
bash src/Build/verify.sh
bash src/Build/test.sh backend phase-five-acceptance human-contract
bash src/Build/test.sh browser
python3 src/Build/test-apple-containers.py
```

Browser checks require Playwright on `NODE_PATH` and its installed Chromium, with `PLAYWRIGHT_BROWSERS_PATH` set for an isolated cache. The implementation run used Playwright 1.62.1 from the local Codex runtime and downloaded its Chromium only into ignored `work/cache/playwright`. No browser tooling enters the production image. Build the frontend before running these fixtures; they use only `fixture.invalid` with intercepted responses and no production credentials. Browser files run serially. Select one with `bash src/Build/test.sh browser boardAcceptance`.

For separately installed branded browsers, run the same fixtures with `PTB_BROWSER_CHANNEL=chrome` or `PTB_BROWSER_CHANNEL=msedge`. The runner refuses unknown channel names. A passing Chromium fixture is not Chrome/Edge or real-account acceptance.

## Required owner checks

Use disposable boards/cards and dedicated agent registrations. Keep the current owner account enabled. Record browser/client version, display/scaling, date and pass/fail for each check. Share only the failed step and sanitized error; do not share links containing invitation tokens, callback URLs with codes, cookies, credentials or worker handles.

| ID | Test to perform | Expected result | Current status |
| --- | --- | --- | --- |
| L1 | As Admin, invite a second real Google identity as Reader. In a separate browser profile, first open the link using a different account, then sign in as the intended recipient and accept it. Reopen the consumed link. | Wrong identity gets no preview/access; intended verified identity joins once, sees only the granted board, can read/history and cannot create/edit/move. A second redemption cannot create another grant. | Required: real identity journey; fixture proof passes. |
| L2 | Change that member to Contributor; create/edit/move/rank disposable work. Then remove the member while its board is open. Test an agent delegated by that member if available. Cancel any outstanding invitations separately. | Contributor actions work; removal immediately ends board/API/delegated access. Refresh/direct navigation returns no private data. Removing membership does not cancel invitations implicitly. | Required with the same real accounts. |
| L3 | Disable the disposable human account under All Accounts, verify its existing session stops working, re-enable it and retry the old session before signing in afresh. | Existing session stays invalid after re-enable; fresh sign-in restores only retained explicit membership. Owner cannot be disabled. | Required with a real non-owner account. |
| L4 | Create a private Copilot CLI and VS Code registration for one disposable board as Reader. Use the generated `/mcp/v3` configuration in clean profiles of **both clients using the same registration**. Try authorization as a different Google user. | Only the configuring owner can authorize. Each client discovers contract/boards/states, cannot see an ungranted board and cannot write. Record independent client versions/results. | Earlier Copilot CLI 1.0.129 v3 Reader/Contributor evidence exists; the shared-registration two-client matrix remains required. |
| L5 | Change that registration to Contributor, confirm old connections lose access and reconnect each client. On disposable data, create/read, start a worker, claim, renew and finish with summary/link; end each worker. Revoke the registration and try reading again from both clients. | Changed access requires fresh sign-in; permitted work completes once; history shows the result; ungranted-board access stays denied; revocation ends both connections immediately. Use new operation nonces for new work. | Required per client; earlier Copilot v3 create/read evidence does not establish the complete flow or VS Code result. |
| L6 | In actual Chrome **and** Edge on the target 1920 × 720 touchscreen, run create/edit/move/reprioritize without drag, search/clear, hidden Done, history, delete/restore, board setup, invitations, agent setup and behavior settings. Repeat essential actions with keyboard. Open the OS keyboard during long text entry; verify save/cancel stay reachable and inputs survive. | Essential actions need no hover/right-click/drag; readable text and targets at actual scaling; visible focus, scrollable content, preserved drafts and reachable controls. Polling/conflicts/disconnection do not lose input or silently submit. | Required. Branded Chrome/Edge are not installed on the verification host; physical touch/OS keyboard cannot be certified by viewport emulation. |

For L4–L5, continued access after an hour is useful evidence but does not prove refresh rotation, lost-response recovery, simultaneous-process behavior or the full per-client refresh gate. Those client-specific release gates remain separately tracked in the OAuth/client documentation.

## Release boundaries

Schema 6 is unchanged. This work does not migrate schema 4/5, reset demo data, implement snapshots or certify durable-volume recovery. Extended standalone service-account redirect configuration remains available through the HTTP API; it is not a new Phase 5 UI requirement. Azure/Amazon human identity providers remain future backlog.

Until the owner announces **v1-complete**, historical contract drafts are not compatibility baselines. Current contracts, security policy and replay/data integrity remain validated. Earlier `/api/v1` and MCP versions are not served alongside the active interfaces; historical documents do not promise support.

## Verification record

On 2026-12-29, on a dirty worktree based on `af4e1e0`, the final `bash src/Build/verify.sh` passed all **40 backend suites**, **20 Node frontend tests**, locked installation/restore, frontend build, solution build/publish, 3 suite-runner tests and 12 local-TLS helper tests. Build output reported zero warnings/errors. The 57-operation human route check and sampled response proof ran through the shared registry. Node was 24.3.0, npm 11.4.2 and .NET SDK 10.0.405; the recorded ASP.NET runtime is 10.0.16. See [stack.json](../src/Build/stack.json) for the digest-pinned SDK, runtime and provisioning images. An earlier complete host run also passed; the final run includes the completed negative response checks.

`bash src/Build/test.sh browser` passed **10 serial production-bundle scenarios** with Playwright 1.62.1 and its Chromium 151.0.7922.34, using the isolated module/cache configuration above. The Reader-downgrade regression failed before the route fix and passed afterward. Chrome and Edge were absent from `/Applications`; neither branded-browser run nor physical keyboard/touchscreen acceptance is claimed.

`python3 src/Build/test-apple-containers.py` passed on Apple Containers 1.2.0: all **40 Linux ARM64 backend suites**, publish, 8 source-context tests, actual engine context exclusions (including the exact public OpenAPI input), non-root/read-only execution, bounded scratch/process limits, HTTP and stop/start checks. The dirty-tree runtime image digest was `sha256:a23c4607561d5ffa12f4e6975692926e6b8a5a1bb96b2d3e8faad4a99f2fb93c`; its retained verified tag is `personaltaskboard:ptb-phase0-49f4d76a-verified`. PID 1 used UID/GID 1654 and zero effective capabilities. NoNewPrivs and Seccomp both reported 0 on this runtime. The test removed its own disposable container; it did not reset or recreate the persistent demo.

These checks do not establish real Google/client interoperability, durable-volume recovery, dependency scanning, image signing or provenance verification. Live rows L1–L6 remain open until the corresponding evidence is supplied; automated success does not close them.

After committing and pushing `987d0f221b34250682fdce92547030b3048cf7966c3b0e92d2a2f9197ebfee9b`, `python3 src/Build/demo.py up --recreate` refreshed the demo once from that clean revision, preserving both named volumes, database and keys. Its build repeated locked frontend installation/build and all 40 Linux backend suites. The running and built runtime image digests both matched `sha256:7ac69867a2eb86184c8d3f2b9decf58573436b78058a07ff86a106f459f4e11f`; OCI labels identify that pushed revision and `source-dirty=false`. Runtime checks, `demo.py status` and `local-tls.py probe` passed readiness, anonymous API denial, trusted HTTPS and the documented isolation checks. Fresh Google/client sign-in and L1–L6 were not performed. A subsequent documentation-only receipt commit does not change the deployed application inputs.
