# Implementation plan

Prepared 2026-12-15. Plan only; no application code, package installation or deployment has been performed. Implement the agreed [requirements](spec.md), [OAuth contract](oauth-contract.md), [operations](operations.md) and [container disk layout](container-disk-layout.md). This plan does not add product scope or select an embedded OAuth-server library.

## Delivery strategy

Build a single locally deployable application in independently reviewable increments. Establish transactional correctness before interface convenience, then prove authenticated MCP work through Codex CLI. Add the rich touch UI and the remaining operational features on top of the same application modules. Public hosting and Microsoft 365 integration follow the local release.

Each phase ends with working artifacts and explicit evidence. Do not claim a client works until its complete sign-in/session/claim/finish path has been exercised. Preserve the current specification documents as the source of agreed policy; record engineering decisions alongside them instead of reopening routine tuning questions.

## Proposed workspace

All application and supporting source lives under `src/`; documentation remains under `docs/`. Create only absent files and inspect existing changes before editing.

```text
src/
  Kanban.Application/       Domain types, commands, policies, transaction interfaces
  Kanban.Storage.Sqlite/    SQLite adapter, schema/migrations, consistent export
  Kanban.Server/            ASP.NET host, HTTP/MCP adapters, authentication, jobs
  Kanban.Web/               React + TypeScript + Vite
  Tests/
    Kanban.Tests/           Contract, provider, concurrency and host integration tests
    Kanban.Web.Tests/       Browser interaction and accessibility checks
  Deploy/                  Dockerfile, Compose, WSL2 overrides, minimal examples
  Build/                   LTS resolver and build/verification entry points
```

These are proposed project/folder names, not a requirement to create an assembly for every feature. Keep the backend small: one host, one application project, one initial storage adapter. Prefer feature modules inside these projects over layers of pass-through wrappers. Build frontend assets into the ASP.NET image; no separate production frontend server or mandatory collector.

## Modules and interfaces

| Module | Small caller-facing interface | Complexity kept inside |
| --- | --- | --- |
| Board/card application | Queries and commands with trusted actor context, expected revisions and operation envelope | Permissions, protected fields, ordering, history, transaction/retry results |
| Worker processing | Start/resume/end, claim-next, renew, release, finish | Name normalization, session binding, per-worker capacity, lease state and atomic handoff |
| Storage | Transaction-scoped reads and conditional mutations; consistent portable export | SQL, isolation/locking, constraints, rank representation, migrations and contention mapping |
| Authentication/authorization | Google human session, OAuth grants/token authentication, trusted actor context | Pending authorization, consent, hashes, code consumption, token lineage, rotation/revocation |
| Snapshot | Produce/validate/activate a versioned stream and manifest | Sanitization, watermark, restore generation, staging, maintenance and compatibility |
| Snapshot destinations | Write/open; optional list/delete capabilities | Local/blob naming mapping, transport, publication completion and cleanup |

HTTP and MCP are adapters to these interfaces. They do not duplicate policy or inspect SQLite tables. MCP is bot-only; human-only operations are absent from tool registration. Human UX calls the API using its authenticated browser session. Shared-credential workers remain distinguishable through original named sessions; labels never become authority.

Storage and snapshot-destination interfaces are separate seams. The storage interface must let application policy read current grants and write conditional state inside one transaction; it must not split authorization/version reads from the commit. No generic CRUD abstraction that makes atomic claim/finish impossible. No speculative second database adapter; prove portability with an explicit contract and SQLite conformance suite.

## Phase overview

| Phase | Deliverable | Depends on | Exit gate |
| --- | --- | --- | --- |
| 0 | Build skeleton and concrete contracts | Existing requirements | Builds coherently; no hidden dependency/contract changes |
| 1 | SQLite provider and transactional mutation foundation | 0 | ETag/replay/journal races pass against real storage |
| 2 | Worker sessions and processing engine | 1 | Exclusive claim, renewal, release, finish and recovery invariants pass |
| 3 | Google owner setup and local human API access | 1; may overlap 2 | Real local sign-in, private board and human/bot policy checks |
| 4 | In-process OAuth + MCP, Codex CLI proof | 2–3 | Authenticated session/claim/finish demonstration; refresh gate closed before enabling refresh |
| 5 | Complete human API and touch UI | 3–4 foundation | Browser workflows at target display; no bypass of ETags or claims |
| 5B | Board entry and in-app access requests (planned addition) | 3–5 foundation; storage preservation checkpoint | Correct sign-in/access-needed states; private request lifecycle; atomic human-Admin approval; two-account and browser evidence |
| 6 | Snapshots, restore, schedules and upgrades | 1–3; UI controls from 5 | Consistent sanitized round trip and failure/recovery tests |
| 7 | Local release: containers, WSL2, OTel and client matrix | 4–6 | Reproducible setup, persistence and supported local client evidence |
| 8 | Internet/Azure/ACME/M365 | Local release | Durable hosted deployment and hosted-client proof |

Basic health/logging and mount awareness begin in phase 0, not at the end; phase 7 completes packaging and operational verification. A temporary local proof is not the complete first release until the agreed UI, backup and administration capabilities also pass. Use disposable proof data in early phases; do not upgrade an existing real installation before phase-6 snapshot/migration safeguards are in place.

## Phase 0 — Workspace, build and contract design

Implementation status (2026-12-15): Phase 0 artifacts and local verification completed; see [evidence and limits](phase-0-evidence.md), [build entry points](build-and-verification.md) and [contract design](phase-0-contract-design.md). The original planning text below is retained. Phase 1 remains the next acceptance milestone.

**Work**

- Inspect the workspace/instructions and preserve unrelated files. Add the proposed minimal solution layout, frontend build and local verification entry points.
- Resolve the latest supported .NET LTS once per build from an official release source. Generate/select a coherent target framework, SDK and ASP.NET runtime image; record exact versions/digests. Do not hardcode the currently installed SDK or independently float incompatible tags. Keep frontend/tool dependencies under their own resolution policy.
- Select the smallest required package set: first-party ASP.NET/SQLite facilities, official C# MCP SDK, React/Vite, and necessary OTel/test tooling. Record purpose and resolved version. No identity server, proxy, generic framework stack or unapproved OAuth library.
- Write the first domain schema and state diagrams for sessions, claims and token grants. Specify content/state, metadata, lease, column-order and administrative-resource revisions separately.
- Finalize HTTP subresource/ETag conventions and named MCP revision arguments; distinguish missing/stale preconditions, permission denial, no-work, already-processing and retryable contention. Define typed results before adapter code.
- Define the MCP application contract-version advertisement separately from MCP protocol, OAuth, snapshot and database versions. Validate the active OpenAPI/MCP request/result/error, ownership and operation semantics. Earlier pre-release drafts need no parallel routes or frozen compatibility checks. Establish a release baseline and enforce compatibility/version migration after the owner's v1-complete announcement.
- Resolve finite operation-window encoding. Recommended implementation direction: authenticated server-issued expiry context/envelopes, scoped to principal/worker or human session, with independent random operation nonces. The accepted lifetime must be verifiable after result deletion and never outlast guaranteed result retention. Keep envelope signing material out of snapshots; bind restore generation. Document bootstrap issuance for session start and avoid requiring custom fields on OAuth endpoints.
- Treat supplied operation IDs/handles as opaque transport fields. Choose routine bounds, Unicode handling and canonical input representation centrally. Specify any HTTP-only transfer operations separately from MCP commands.

**Outputs**

- Buildable empty projects, documented minimal setup, a domain/contract design note, initial OpenAPI/MCP schema drafts and provider transaction contract.
- Build metadata that identifies the resolved LTS stack; frontend production assets can be included in the host image.

**Exit evidence**

Clean build with the same target/runtime combination; schema review against R3.4/R3.5; operation-window proof covers purged results, retention-setting changes, restart and restore-generation invalidation. No authentication bypass added for convenience.

## Phase 1 — Persistence, ETags and atomic results

Implementation status (2026-12-16): Phase 1 implemented and the mandatory real-SQLite gate passed on macOS and Linux ARM64. See [transaction design and acceptance evidence](phase-1-sqlite.md). Phase 2 remains next; no real authentication or worker-tool flow is claimed.

**Work**

- Add SQLite migrations for installation/generation/change sequence; boards/columns/cards/tags; revision domains; identities/board and column grants; sessions/claims; operation results; immutable history/audit. Add authentication tables before phase 4 requires them. Keep durable secret/key material logically separate from exportable records.
- Use real transaction-scoped storage with conditional updates and constraints. Inject first-party time/crypto abstractions where needed for deterministic expiry and secure values; do not let a test fake become the production concurrency mechanism.
- Implement core board/card create/query and protected edit, tag and anchor-rank commands with atomic authorization/version checks. Return updated relevant revision tokens only after commit.
- Append history/audit and one installation-wide change sequence per state-changing transaction, with event indexes for multiple entries. Reads/replays/no-ops do not increment that sequence. Keep journal labels distinct from resource revisions.
- Persist successful mutation results and no-work atomically with their effects. Scope IDs correctly, reject changed inputs, retain the original configurable deadline, and authorize before replay. Do not cache failed/rolled-back commands as successes.
- Implement stable order representation, index access/availability/priority, and bounded query/cursor contracts. Rank compaction must preserve observable order and affected revision semantics.

**Exit evidence — mandatory first acceptance gate**

Use independent connections to a real temporary SQLite database, deterministic synchronization barriers and a controlled clock:

1. Two state-changing commands with the same expected revision: exactly one succeeds, one conflicts, no lost update.
2. Missing/wrong-domain/stale-generation revisions fail without partial effects, including Admin/override paths.
3. Forced failure between state and history/result writes rolls back the entire transaction.
4. Identical concurrent operation IDs commit once and replay; changed inputs conflict; expired IDs reject after result purge.
5. Revision-domain independence and journal numbering persist across restart.

Exercise the application/storage interface used by production callers; do not replace these tests with mocked repository calls.

## Phase 2 — Named worker sessions and atomic processing

Implementation status (2026-12-16): Phase 2 engine and required real-SQLite races passed on macOS and Linux ARM64; see [worker design/evidence](phase-2-workers.md) and [review](phase-2-review.md). Phase 3 real human sign-in/setup remains next. No production authentication or client integration is implied by the library proof.

**Work**

- Implement normalized unique worker names, principal-bound session handles, start/result replay, resume, end-and-release and 24-hour idle cleanup. Store actual session-instance identity on claims so reused names cannot inherit work.
- Implement claim-next with permission eligibility, any-matching preferred tier then priority, nonmatching fallback, and one live claim per worker across all boards. Compute effective preferences once for the original operation. Empty result includes the 30-second default retry suggestion.
- Implement 30-minute live leases and 5-minute renewal guidance; configurable validation and server-time expiry. Heartbeats affect lease revision only.
- Implement finish as one transaction: content revision/current owner/live claim/destination checks; move to lowest priority; release; preserve latest tags; append optional summary/links, history, journal and operation result.
- Implement voluntary release and end-session release in place; human Admin recovery/override with reason. No direct claim-by-ID or agent recovery tool.
- Make expired/reassigned/ended ownership unambiguously reject, even when tokens, credentials or names are reused. Disconnection does not release automatically.

**Exit evidence**

Race two workers for one card; multiple workers for a full ordered column; the same worker across two boards; tag/rank changes against claim; renew against finish; recovery against finish; end against reassignment. Verify exactly-one ownership, correct preference/fallback, no false no-work on contention, no claim resurrection and all-or-nothing history. Confirm metadata/heartbeats do not invalidate a valid finish, while changed content or lost ownership does.

## Phase 3 — Real local human sign-in and setup

**Work**

- Add Google OIDC plus secure cookie/CSRF handling using first-party ASP.NET facilities. Validate issuer/subject and safe return URLs; preserve the canonical localhost base URL.
- Provide a setup-only identity-discovery helper so an operator can obtain their verified Google principal before configuring owner access. It grants no board access. Validate minimal owner/client/certificate configuration; no first-user bootstrap or alternate development login.
- Implement trusted actor contexts: human browser session, delegated bot and workload identity are different contexts. Only the direct human path can satisfy human-only operations; there is no caller-supplied human flag.
- Add idempotent owner setup for one named empty Ready/Doing/Done board; keep additional boards private until explicit grants.
- Expose the minimal local API for the next vertical slice. Tests may inject trusted actors inside the test host only; production endpoints must retain actual authentication and checks.

**Exit evidence**

Actual localhost Google sign-in and owner setup; a second identity cannot access private boards; wrong issuer/subject/missing owner binding deny safely; cookie/CSRF/return-url tests pass. Human Contributors can edit/move unclaimed cards without a claim; agents cannot use that human permission.

**Operator inputs, not planning blockers:** Google OAuth registration/secret, verified owner issuer/subject/label, trusted localhost certificate and initial board name. WSL2 trust/runtime configuration is verified in phase 7. No need to configure a public domain, Azure or ACME to run this phase.

Implementation status (2026-12-16): Google OIDC, secure human sessions, explicit owner binding, initial-board setup and the minimal human API are implemented. Real localhost Google sign-in, owner setup and session persistence through restart passed. A second real Google identity signed in and received an empty private-board listing; direct private-column access returned no data. The 221 deterministic checks passed locally and in Apple Containers. Phase 3 exit evidence is complete; see [Phase 3 evidence](phase-3-human-auth.md). The final standards/specification review cleared the HTTPS and liveness follow-up fixes.

## Phase 4 — Application-owned OAuth and Codex CLI MCP proof

Status: implemented and verified for Codex CLI 0.153.0 with the tested default local credential store/home. [Implementation/evidence](phase-4-oauth-mcp.md) and [CLI setup](codex-cli-setup.md). G4 proof and explicit operator approval are complete; production refresh uses strict affected-family replay revocation. Other clients/store configurations retain their separate acceptance gates.

**Work**

- Implement resource/authorization metadata, fixed Admin registrations, authorization-code/S256 PKCE and safe consent continuation. Keep Google callback state separate from downstream client state. Use the configured canonical resource and exact registered callbacks.
- Before the CLI proof, provide a minimal Google-authenticated human-Admin API and documented setup workflow to register exact client callbacks, provision registered identities/credentials and assign board/column grants. Use the same application services and mutation preconditions as the later administration UI; do not depend on phase 5, direct database edits or a bootstrap authentication bypass. Keep global security configuration deployment-controlled.
- Implement hashed opaque tokens, 60-minute default access lifetime, current grant/credential/principal checks and immediate revocation. Implement confidential client credentials, one-time secret display, overlap/lineage-aware revocation and disabled-identity handling.
- Implement board-scoped delegated consent with Reader/Contributor ceilings, explicit expansion re-consent and immediate narrowing. A direct human Admin's global access never implicitly grants a bot all boards.
- Implement refresh rotation, 30-day idle expiry, per-connection family state, atomic consumption and no absolute expiry. OAuth request errors/replays follow protocol rules, not application operation IDs.
- **Close G4 before enabling refresh:** test actual client refresh/credential-store behavior, including lost responses and simultaneous processes, and propose standards-compatible affected-family recovery. Do not decide an unsupported grace window, disable the replay defense, or adopt a new library silently. Other phases and short-lived non-refresh proofs can proceed while this gate is isolated.
- Wire the official MCP SDK's Streamable HTTP adapter to the application commands. Register bot-allowed tools only. Tools carry session handles, operation envelopes and named revisions explicitly; no required custom headers/cookies/transport sessions.
- Publish authentication/session instructions and secure local Codex CLI registration examples. Config examples contain placeholders/environment references, not real secrets.

**Exit evidence**

A real Codex CLI connects over localhost HTTPS, authorizes, starts `Quality-1`, creates/reads permitted work, claims by preference/priority, renews, finishes with optional summary/links, and demonstrates a conflict/retry without duplicate effects. Repeat with two worker names sharing credentials. Verify changed/expired/revoked tokens and missing board access deny. Show human-only tools are absent, not merely hidden by instructions.

Start from a clean installation and provision the CLI registration, identity and grants through the documented human-Admin workflow. Verify non-Admin humans and bot credentials cannot invoke that provisioning path. Record Codex CLI refresh evidence using the per-client gate below before declaring refresh support.

Protocol tests cover code binding/expiry/single use, PKCE mismatch/downgrade, unsafe redirects, issuer/resource/client/scope mismatch, refresh replay/rotation, family isolation and token lineage. No JWT/JWKS dependency for Kanban access tokens; upstream Google validation remains required. Record the exact SDK/protocol/client versions proved.

## Phase 5 — Complete board API and touch UI

Board setup groups preferences, workflow states and agent controls. Deleted cards open from the toolbar. [Column accents](phase-5-board-api.md#column-accents) are personal display preferences scoped to the browser, account and board.

Human Admins can [soft-delete and restore cards](phase-5-board-api.md#soft-delete-and-restore-api-r28) through the UI and HTTP API. The human Admin [override](phase-5-board-api.md#human-admin-override-of-a-claimed-card) and [claim recovery](phase-5-board-api.md#release-a-claim-without-editing-the-card) actions are implemented. [Worker results](phase-5-board-api.md#worker-results-in-card-history-r33) are available in card history through the UI, HTTP and MCP.

[Cross-column drag](phase-5-board-api.md#moving-between-states-by-drag) uses the same movement command as Card details. Same-column drops use stable priority anchors. [Conditional writes](phase-5-board-api.md#board-setup-conditional-writes) cover board and state administration and [edits, moves, tags and ranking](phase-5-board-api.md#conditional-card-changes). The active human interface is `/api/v2`; earlier routes are not supported. Compatibility guarantees begin only after the owner's v1-complete announcement; see [the contract policy](operations.md#r615-published-interface-contracts).

The [authenticated queries](phase-5-board-api.md), create and edit dialogs, ownership details, touch controls, prefix search and Done inactivity filter are implemented. The [Phase 5 acceptance checklist](phase-5-acceptance.md) tracks current automated evidence and the live-account, client and physical-display gates still required before phase completion.

Owner addition (2026-12-29): [Phase 5B](board-access-requests.md) plans board-entry sign-in versus request-access behavior and an in-app Admin approval workflow. It is not implemented. Existing L1–L6 acceptance can continue; overall Phase 5 signoff also requires the new 5B slice and L7 evidence. This does not reopen the selected OAuth refresh profile or add backward compatibility before v1-complete.

[Stable links and QR codes](phase-5-board-api.md#board-links-and-qr-codes-r17) are implemented for R1.7. [Connect AI Agent](phase-5-board-api.md#connect-ai-agent) is implemented for Codex CLI. Live Contributor and Reader checks passed, including write denial and ungranted-board search denial.

[Board grant writes](phase-5-board-api.md#board-grants) support optional grant-specific HTTP validators and required update revisions. The Members view lists explicit human grants and supports confirmed board-role changes. State-specific restrictions have been removed for humans and agents, including existing grants; see [agent setup](copilot-agent-setup.md) for the contract and reconnect transition. Under System settings, the Admin-only Users section separates Authorized Users, Invites and Pending Responses. All Accounts controls installation-wide human account status.

Owner addition (2026-12-29): implement an [opt-in task move sound prototype](move-sounds.md), advancing the verified 1897 Dukas phrase for every committed between-state move, including agent moves. This is a small local UI feedback feature; general notifications remain deferred. Default off, bounded bursts, quiet initial/reconnect baselines and no durable security/schema change. Acoustic quality and autoplay behavior require live browser feedback.

**Remaining Phase 5 work**

| Area | Next deliverable |
| --- | --- |
| Board entry and access requests | AR-01 implemented in Phase 5B; AR-02–AR-08 remain planned: signed-out sign-in, signed-in requests, private lifecycle, Admin review/approval, contracts and L7 acceptance. Resolve the schema-6 preservation approach before promising deployment. |
| Invitations and membership | Real Google invitation/role/removal/account-status journeys: acceptance rows L1–L3. Deterministic handler/SQLite and UI proofs are in the shared suites. |
| Identity and client administration | Complete the real client board-role/revocation matrix in L4–L5. Extended standalone client redirect configurations remain API-only. |
| System settings and private agents | Complete both clients using one shared Copilot CLI/VS Code registration, including owner isolation and permitted processing: L4–L5. Schema 6 can reopen schema-6 data; schema-4/5 upgrades are not implemented. |
| Behavior settings | Global defaults/board overrides, disable/reset/inherit and effective source are implemented and covered deterministically. Complete physical touch, keyboard and branded-browser acceptance: L6. |
| Contracts and acceptance | Sampled actual HTTP response schemas, permission failures, HTTP/MCP history/search parity and real-storage cursor/reopening proofs are automated. Complete Chrome/Edge and OS-keyboard target-display evidence in L6. See the [acceptance checklist](phase-5-acceptance.md) for exact scope and limits. |

**Work**

- Complete `/api/v2` queries/commands and OpenAPI alongside stable bot tool schemas. Preserve one application policy implementation; HTTP and MCP encode the same domain outcomes.
- Build board picker, name/URL/QR navigation, compact landscape columns, details/edit forms, create/move, tags and actual owner display. Render the agreed plain text and safe links.
- Verify [same-column priority drag and touch controls](phase-5-board-api.md#same-column-priority-r26) with the same anchor-based command, never numeric partial-list positions. Initially load 50 cards per column and Load more; the server still searches the complete eligible queue for claims.
- Define cursor/order reconciliation when cards are reranked, moved or deleted between pages. Detect stale traversal and reconcile explicitly without silently dropping or duplicating cards; apply the same query contract to API/MCP and browser loading.
- Add simple case-insensitive board search, tag/column filters, hidden Done controls/counts and the configurable 24-hour inactivity filter.
- Enforce Done as nonclaimable and support authorized human reopening; agents cannot move an unclaimed Done card to bypass their own-claim rule. Implement the R2.5 inactivity calculation and verify that reads, polling and operational logging never reset it or turn time-based hiding into a mutation.
- Verify the five-second default and device-level refresh intervals, including manual refresh preserving scroll, selection and unsaved edits. Conflicts keep drafts and require deliberate reread/reconciliation. Offline state never queues a write.
- Complete human administration: board membership/invitations, user/registered-identity status, explicit client/credential management, human-only recovery/override, intermediate columns, global defaults/board overrides, soft delete/restore and immutable history pages of 50.
- Provide **System settings → My agents → Connect AI Agent** to signed-in users, with explicit board and role selection bounded by current access. Show Users only to installation Admins; do not expose legacy agent administration in System settings. Reuse explicit provisioning, CSRF protection, audit and operation replay handling; generate a unique client ID once and return the same result on an exact retry.
- After success, show a selectable, copyable [Codex configuration](codex-cli-setup.md) with a safe unique server key, canonical URL, public client ID, callback URL and port. Provide a matching login command with role-appropriate scopes. Support manual copy, reopening configuration and revoking access. Keep secrets, tokens and approval overrides out of the snippet.
- Implement intermediate-column removal as one transaction: reject active claims, require a same-board destination, migrate cards/order, clean obsolete grants, remove the column, revise and audit without broadening selected allowlists. Preserve deleted-card references and require a valid destination on later restore. Restrict deleted-card history to Admins independently of ordinary board-history access.
- Keep global security/bootstrap deployment-controlled. Admin-only snapshot screens are delivered with phase 6. Do not build a squad manager or whole-board deletion/archive.

**Exit evidence**

For Connect AI Agent, test keyboard and touch, clipboard denial, duplicate submission, owner isolation, role ceilings and server-side denial for agents. Legacy interactive enrollment and consent are removed; existing legacy interactive connections are denied. Retain Admin-provisioned confidential service accounts and their client-credentials flow. Use the generated private configuration in clean client profiles with real sign-in and automatic authorization. Verify `contract_info`, `boards_list` and `columns_list`, denial on an ungranted board, Reader write denial and a permitted Contributor action on disposable data. Verify callback mismatch rejection and immediate access loss after revocation. Record each client version and outcomes without credentials.

Chrome/Edge verification at 1920 × 720, touch without drag, keyboard/focus and on-screen keyboard. Exercise adding cards, moving/reprioritizing, conflicts, filters and editing while polling. Verify Reader/Contributor/Admin behavior, invitations bound to verified identity, claimed-field protection, column removal/grant cleanup, deleted-card restoration and immutable history. All human-only APIs deny bot credentials independently of UI controls.

Explicitly verify Done claim rejection and human reopening; inactivity at the hide boundary, disabled hiding, include-hidden counts/direct reads and visibility after edits; pagination across concurrent rerank/move/delete with explicit reconciliation; column removal racing claim acquisition with all-or-nothing migration and no grant expansion; and denied Reader/Contributor access to deleted-card history through API/MCP as applicable. Use controlled time and real storage for these policy/race checks.

## Phase 5B — Board entry and access requests

Status: AR-01 implemented; AR-02–AR-09 planned. [Feature design and task breakdown](board-access-requests.md) is the detailed source for this increment.

**Work and sequence**

- AR-01: **Implemented** — distinct home/board entry states, canonical sign-in return paths and retryable service errors; real Google/physical display remain unverified.
- AR-02: settle current-data preservation, durable request projection, expiry, duplicate/rate bounds and restart/concurrency behavior. Start with the existing schema-6-compatible invitation/audit pattern; if a schema upgrade is necessary, explicitly attach the Phase 6 safety dependency rather than silently migrating or resetting the demo.
- AR-03–AR-04: add trusted human applicant operations and atomic human-Admin decisions, including cancellation, existing membership, account disable and stale-approval invalidation.
- AR-05–AR-06: add requester states and **System settings → Users → Access requests**, preserving current-board scope, optional icon labels, confirmations and offline/retry rules.
- AR-07–AR-08: publish only implemented HTTP schemas; extend shared backend/browser proofs and collect real Google/Chrome/Edge evidence. Human-only operations stay absent from MCP.

**Exit evidence**

Cover the entry matrix, unknown/private-target non-disclosure, applicant isolation, Reader-default/explicit-Contributor approval, pending/decline/cancel/expiry, duplicate and lost-response retries, competing decisions and no grant revival after membership removal. Use real SQLite, both host/Linux gates, production-bundle browser tests and live L7. A pending request never substitutes for current authorization. Existing L1–L6 remain separate gates.

## Phase 6 — Snapshots, restore and upgrade safety

**Work**

- Define a versioned portable sanitized format/manifest. Create consistent exports through the storage interface during normal writes; include full data/history and one correct generation/change watermark. Never recursively copy the volume or accidentally export token/credential/handle/replay secrets.
- AR-09: include the access-request workflow in export/restore and upgrade design. Pending requests and replay contexts are nonportable security state; retained decision history must not revive requests or grants after generation replacement. Resolve any explicit schema-deployment dependency identified by Phase 5B before upgrading existing data.
- Standardize stream metadata and naming by installation/generation/last-change/time/unique snapshot ID. Add bounded staging, validation, checksums and publish-only-on-completion. Multiple exports of the same state do not collide.
- Add HTTP client-file upload/download and snapshot destination adapters for local storage and Azure Blob; credentials stay deployment-controlled. Optional list/delete capabilities support managed retention. No arbitrary filesystem paths/URLs and no large binary MCP results.
- Implement human-Admin-only replace import: validate/migrate supported older formats in staging, reject newer/unsupported formats, confirm target, enter maintenance, activate completely or keep a recoverable prior dataset. Preserve history and target owner/config secrets; start a new generation, clear claims/sessions/tokens and invalidate stale revisions/operation windows. Require workers to reauthenticate/re-provision and claim again.
- Preserve original history provenance and append an attributed restore/recovery event for each claim cleared during activation, linked to the restore operation and original claim. Activate those events with the restored dataset so a crash cannot publish cleared claims without their audit evidence.
- Add daily schedule, configurable 28-day trim with newest-complete safeguard, nonoverlapping retry/backoff and persistent failure status. No failed snapshot triggers trimming, and ordinary backup failures do not stop the working board. Only narrowly authorized internal jobs automate snapshots; bots cannot invoke human-only operations.
- Wire verified pre-migration snapshots into startup upgrades. A failed required backup/migration blocks readiness. Document recovery of excluded keys and credentials; an old image alone is not a database rollback.
- Hold an exclusive upgrade/maintenance boundary across pre-migration snapshot verification and migration, excluding application writes and competing startup processes. Define durable activation/recovery state for restore and migration interruptions; restart must identify a complete dataset or remain unready with explicit recovery guidance. Never automatically import a sanitized snapshot or run an incompatible old binary against the upgraded schema.

**Exit evidence**

Export while claim/finish traffic runs and prove data/watermark consistency. Seed identifiable secrets and verify absence from archives, metadata and temporary/export paths. Restore into a fresh instance and an existing target; verify history, settings, access data, generation isolation and no revived claims/credentials. Corrupt/truncated/oversized/newer snapshots leave live data untouched. Exercise provider partial failures, restart, missed schedule and retention newest-only behavior with a controlled clock.

Verify every cleared claim has an attributed restore/recovery event and prior history remains unchanged. Race two startup processes and a mutation against the upgrade boundary. Inject process termination during migration and restore activation, including dataset publication; restart must expose only a complete valid dataset or stay unready with the prior dataset recoverable. Verify failed snapshot verification prevents migrations and recovery never silently revives credentials or repeats destructive activation.

## Phase 7 — Local release, WSL2 and operations

**Work**

- Package one ASP.NET + built-React image, non-root where practical, with documented `/data`, certificate/key/secret and staging mounts from the disk-layout contract. Provide minimal Compose startup and WSL2 equivalents; keep development cert generation/trust outside the image.
- Implement [startup, liveness, readiness and Admin wellness](operations.md#r616-health-and-opentelemetry), OTel traces/metrics/logs via optional configurable OTLP, runtime/build metadata and Admin operational status. Begin instrumentation in earlier phases and finalize coverage/redaction here. No mandatory collector or product vendor.
- Verify configured latest-LTS build resolution, asset generation, migrations and pre-upgrade backup on container recreation. Preserve the actual resolved artifact/digests for rollback, without silently changing a running deployment.
- Add real Codex desktop and GitHub Copilot VS Code/CLI setup and end-to-end tests. Do not assume desktop environment variables, callback formats or credential sharing match CLI. Distinguish per-connection OAuth state from named worker sessions.
- Apply the per-client refresh gate independently to Codex desktop, GitHub Copilot in VS Code and GitHub Copilot CLI; Codex CLI evidence alone does not certify their credential stores or recovery behavior.
- Run the current OpenAPI/MCP checks before local release, including semantic contract cases beyond schema comparison. Once the owner announces v1-complete, establish that release baseline and require explicit version/migration changes for incompatible contracts.
- Document minimal required values, advanced overrides, backup/restore, secret rotation, known client limits and failure recovery.

**Exit evidence**

Clean first setup and subsequent one-command Compose startup, host and WSL2; real Google sign-in; durable data/key state across recreation; no secret/handle/card contents in telemetry; absent/broken collector does not break the app; backup warning does not fail ordinary readiness; migration failure does. Verify the common provider race suite and browser flows in CI, plus live client proofs with operator test accounts. Keep credentialed manual checks distinct from deterministic CI tests.

## Phase 8 — Internet deployment and hosted clients

**Work**

- Implement [R6.17 orchestrated deployment](operations.md#r617-orchestrated-deployments-phase-8). Evaluate Azure Container Apps and Kubernetes separately. Supply reproducible configuration for validated targets and record unsupported combinations.
- Select Azure hosting with SQLite-compatible durable local storage; one instance only. Verify mounted filesystem locking/durability and data preservation under replacement, not just nominal volume availability.
- Configure public domain and canonical base URL, OAuth callbacks/resource/issuer, credential separation and intentional migration from localhost. Do not silently accept old audience/callback assumptions.
- Choose one workable ACME helper/challenge path or optional platform-managed TLS. Direct Kestrel is supported; no required reverse proxy. Keep helper state/certificates outside snapshots and test renewal/activation/reload or controlled restart.
- Assess Client ID Metadata Documents (CIMD) against actual hosted client requirements and the [OAuth contract](oauth-contract.md). Record compatibility gaps and security review before deciding whether to implement CIMD. Keep DCR excluded.
- Package and test Microsoft 365 Copilot's actual supported OAuth/MCP integration in the target tenant. Validate permissions, refresh, named-session tool use, public reachability and the human/bot split.
- Apply the per-client refresh gate to the selected M365 host/tenant integration and rerun contract compatibility checks before public release. Record unsupported combinations explicitly.

**Exit evidence**

Verified public TLS renewal and restart behavior; durable Azure state; health/telemetry and backup status; real hosted M365 task processing. Record restrictions explicitly. Cloud credentials/domain/tenant details are prerequisites for this phase, not the local release.

## State setup and column ordering follow-ups

[Compact state setup and shared ordering](phase-5-board-api.md#reordering-states-in-board-setup) are implemented in Phase 5. The remaining backlog is outside the Phase 5 exit criteria.

- Add direct grab handles on board column headers. Preserve card dragging, horizontal scrolling, fixed endpoints and non-drag alternatives.
- Consider expanding **+ Add state** at the insertion point with Enter, Escape, batch input, validation and focus retention. The current compact input appends states before Done.

## Future feature — Search history

Let people reopen recent searches from the board search box, including filters such as `tag:`, `assignedto:` and `state:`. Selecting an entry should reapply the query to the current board using current permissions.

Proposed behavior: keep a short, deduplicated list per account and board on this device. Record completed searches only, skip intermediate keystrokes, and keep results and card contents out of history. Support keyboard and touch selection, removing individual entries and clearing history. Clearing the active filter should leave history intact.

This is a backlog item outside the Phase 5 exit criteria.

## Future feature — WebSocket board-change notifications

- [ ] Add WebSocket client notifications for committed board changes so connected clients refresh affected board data promptly, including changes made by agents or other users.
- [ ] Route each distinct committed state-change notification through client `OnStateChange`, tying note playback to that event. Preserve the existing opt-in sound controls, bounded bursts and quiet initial/reconnect baselines; deduplicate notifications so the same move cannot play twice. Other board updates do not trigger a move note.

Preserve board authorization, draft edits, selection and scroll position. Reconcile current state after reconnecting and retain polling/manual refresh as a fallback. Verify change delivery, reconnect recovery and denial of unauthorized subscriptions.

This is a future backlog item outside the Phase 5 exit criteria. The initial polling behavior in R5.3 remains unchanged until implementation.

## Future feature — Additional human identity providers

Add trusted human sign-in providers for Azure (Microsoft Entra ID) and Amazon alongside Google. Confirm the intended Amazon identity service and supported Entra account/tenant scope before implementation; explicitly configure trusted issuers and audiences rather than trusting every tenant by default.

Preserve issuer-and-subject identity boundaries, existing Google access and default-deny board permissions. Define any account-linking and migration behavior explicitly; matching email addresses alone must not grant access. Update the authentication contract and operator setup documentation, and verify valid and rejected sign-ins plus board authorization with deterministic tests and real provider accounts.

This is a future backlog item, not an implemented provider or an additional Phase 5 exit criterion.

## Verification policy

- **Per-client refresh gate:** for each selected client/version and credential-store configuration, record successful rotation, lost-response retry, simultaneous refresh attempts, shared-store/multiple-process behavior, affected-family isolation and forced reauthorization/recovery. Validate the selected G4 policy without weakening replay defense. Do not declare that client's refresh support complete until its evidence passes; mark unsupported or non-refresh combinations explicitly and keep refresh verification separate from short-lived access-token proofs.
- Prioritize transaction/concurrency, protocol security, permissions, data portability and touch workflows. Avoid tests that merely mirror getters, wrappers or configuration declarations.
- Test storage concurrency against real SQLite with separate connections; apply the same conformance suite to every future adapter. Control time for leases/retention instead of long sleeps.
- Test mutation outcomes through the application interface and adapter contract checks; browser tests cover user interactions and conflict preservation.
- Keep production authentication enabled. Test-only actor/clock/failure fixtures must not ship as reachable bypasses.
- Establish concrete representative load fixtures for tens of workers/thousands of cards and record measured latency/contention. No unmeasured throughput promise; investigate failures before broadening scope.
- A phase passes once its relevant checks pass. Repeat/broaden only for changed behavior, failures or unresolved concerns.

## Requirement-to-evidence map

This is a grouped coverage index, not a substitute for the source requirements or phase gates. During implementation, link each row to the actual test results or dated manual evidence; planned checks are not passing evidence.

| Requirements / source | Delivery phases | Required acceptance evidence |
| --- | --- | --- |
| R1.1–R1.7, R6.1, R6.5: shared services, boards, addressing, workspace and scope boundaries | 0–5 | Shared API/MCP policy; idempotent empty-board setup; private additional boards; stable URLs/QRs after rename; no squad authority |
| R2.1–R2.4, R2.6–R2.7: cards, columns, ordering, rework and claimed edits | 1–2, 5 | Real-storage revision/anchor races; ranked arrivals; protected edits; Done claim rejection and authorized reopening |
| R2.5, R5.4–R5.5: hiding, counts, search and pagination | 1, 5 | Controlled-time inactivity checks; complete filtered queries; concurrent order/cursor reconciliation; include-hidden/direct-read behavior |
| R2.8–R2.10: deletion, column removal and history | 1, 5 | Atomic card relocation and legacy-grant cleanup; restore destination handling; immutable ordered history and deleted-history access checks |
| R3.1–R3.9, R6.2, R6.12, G1: worker processing, revisions, retry and storage | 0–2, 4, 6 | Provider race/rollback suite; preference/capacity/lease/session checks; finite-window replay expiry; restart and restore-generation isolation |
| R4.1–R4.10, G2–G3: human identity, membership and actor boundaries | 3–5 | Real Google sign-in; default-deny boards; invitation redemption; current board roles; human-only denial for bots |
| R4.11, OAuth contract F1–F5, G4 | 3–4, 7–8 | Clean-install Admin provisioning; protocol/code/token/lineage tests; consent intersection; per-client refresh/recovery evidence |
| R1.7 refinement, R4.12: board entry and access requests | 5B; restore integration in 6 | AR-01–AR-09; session-aware entry, private applicant lifecycle, atomic human-Admin approval, no stale grant revival and live L7 |
| R5.1–R5.3, R5.6: touch, freshness and disconnects | 5, 7 | Chrome/Edge target-display and keyboard checks; polling preserves drafts/scroll; deliberate conflict reconciliation; no queued offline writes |
| R6.4: configuration | 0, 5, 7 | Validated bounds/precedence; effective value/source; reset-to-inherit and explicit disabled values; human-only global defaults |
| R6.7, R6.14: snapshots and upgrades; operations snapshot/upgrade sections | 6–7 | Sanitized consistent round trip; attributed claim clearing; retention/failure tests; exclusive upgrades and process-crash recovery |
| R6.3, R6.6, R6.8–R6.10: deployment; container disk layout | 0, 7–8 | Host/WSL2 recreation and mount persistence; certificate trust; SQLite filesystem checks; public TLS renewal/activation and Azure durability |
| R6.11, R6.13: capacity and builds | 0, 7 | Measured representative worker/card fixtures; coherent resolved LTS build/test artifacts and recorded versions/digests |
| R6.15: published contracts | 0, 4–5, 7–8 | Current version advertisement, OpenAPI/MCP schemas and semantic cases; compatibility baselines and migration guarantees after the owner's v1-complete announcement |
| R6.16: health and telemetry | 0, 7 | Probe status transitions during startup, storage failure, recovery and draining; separate wellness alerts; redaction/correlation; bounded exporter failure isolation; backup warnings without ordinary downtime |
| R6.17: orchestrated deployment | 8 | Per-target probe and ingress checks, overlapping rollout with a single writer, termination during a write, rescheduling with data and keys intact, failed mount refusal and safe rollback under R6.14 |
| R1.8: named client rollout | 4, 7–8 | Exact-version sign-in/session/claim/finish proofs for each client; separate refresh evidence; recorded connectivity/unsupported limits |

## Completion definition

The local first release is complete after phases 0–7, including the explicitly added Phase 5B, pass their gates: the full agreed board/identity/worker experience, access-request approval, backups/restore, Docker/WSL2, operations and supported local-client evidence. Phase 8 completes the selected public/Azure/M365 rollout. No phase silently includes deferred squad management, extra database implementations, replicas, stdio, offline writes, full workflow engines or board deletion/archive.

Start with phase 0 and the phase-1 optimistic-concurrency acceptance proof. Refresh recovery is the only remaining user-facing security gate; close it with client evidence before enabling that flow. Routine engineering choices should be documented and implemented without another long questionnaire.
