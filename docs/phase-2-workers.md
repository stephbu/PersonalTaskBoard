# Phase 2 — Named worker sessions and atomic processing

Implemented and verified 2026-12-16 after the reviewed Phase 1 commit **d962db4**. Phase 2 passed the final standards/specification review and a fresh local and Apple Containers verification before committing. This is the shared application/storage engine; real Google sign-in, authenticated HTTP/MCP adapters and client certification remain later milestones.

## Sessions and authority

`WorkerApplication` accepts trusted authentication output plus explicit opaque session handles. Start, resume, end, claim-next, renew, release, finish and human-Admin recovery share `MutationPipeline` and the real SQLite transaction boundary. `ExecuteBoardAsync` resolves a worker handle inside that same transaction before applying the existing card-edit/tag/rank policy. Transports must not construct worker authority from caller-supplied labels or session-instance IDs.

Names are trimmed, NFC-normalized and invariant-uppercase for uniqueness within a principal; display spelling is retained. Every successful start creates a new random session-instance ID and a 256-bit random opaque handle. Only its SHA-256 hash is stored on the session. The same authenticated principal may operate multiple named workers, but each command resolves the original handle/instance. Names and routing labels never grant board access. Sharing credentials remains one trust boundary, not cryptographic isolation between workers.

`IssueStartContextAsync` authenticates the principal and binds a finite operation window to principal/name without requiring an existing session or taking over that name. Another operation cannot start an active name. An original start retry retrieves the original handle and reports current ended/expired state without reactivation. Established context issuance validates the original handle, principal and logical session state inside the transaction. Context issuance does not use cookies, custom headers, MCP transport sessions or token lifetime as worker identity.

Successful fresh authenticated worker activity refreshes LastActivity; rejected operations and pure replays do not. Established context issuance also counts as authenticated activity, while name-only bootstrap issuance cannot keep another session alive. Session idle duration is captured at start and persisted on that session (default **24 hours**); timing-policy changes apply to newly created sessions. This prevents an increased timeout from reviving an already logically expired handle. A live unexpired claim protects its owner from idle expiry. End releases only that instance's owned live claim, in place. Disconnect alone does nothing.

`CleanupAsync` is a trusted maintenance entry point, not a human/bot permission or transport endpoint. Each transaction handles at most 200 expired claims and 200 idle sessions, preserving attribution and history. A host job should repeat nonempty batches as needed. Host scheduling/wiring follows real configured application startup; no background job or authentication bypass was added to the shell-only host. Start can retire its own idle prior name, and claim-next can retire relevant expired claims without waiting for the job.

## Claims, leases and completion

Claim-next checks current Contributor and source-column permission, then selects across the complete eligible column using any matching preferred-tag tier followed by priority, with ordinary-priority fallback. Active claims and deleted/Done cards are excluded. Omitted preferences inherit immutable session defaults; an explicit list replaces them, and an empty list disables preference. Effective preferences are captured in the original result, not recomputed on replay.

SQLite immediate transactions plus conditional assignment and unique live-card/live-worker indexes enforce one owner per card and **one live claim per principal/name across all boards**. Actual session-instance identity is also required. No direct claim-by-card-ID application command was introduced. No-work is distinct from already-processing, permission denial and bounded contention; it includes the default **30-second** retry suggestion. A fresh poll needs a fresh nonce; replaying an old no-work result remains empty even after work appears.

Default leases are **30 minutes**, with **5-minute** renewal guidance. Renewal requires the original active instance, claim ID, current lease revision, current access and an unexpired server-time lease; it sets expiry to transaction time plus the configured duration. Only the lease revision advances. Authorized renewals have no absolute processing-time cap. Expired, released, recovered and finished claims never return to Live; reassignment creates a new claim ID.

Finish checks content/state revision, original session/current claim, live lease and an authorized different same-board destination. It deliberately requires no cached metadata, lease or order revision. The transaction preserves current tags, appends the card at destination lowest priority, advances affected content/metadata/order and claim-lifecycle revisions, writes optional summary and HTTP(S) links independently, and commits completion/history/audit/retry result together. Reference URLs are validated and never fetched. Unsafe schemes/userinfo or invalid input leave everything unchanged. Completion records are immutable.

Release requires the current lease revision and preserves column/rank/content/tags. Human Admin recovery requires a reason and current lease revision, clears ownership in place and never directly reassigns. Bot and non-Admin paths cannot satisfy human-only authority. `ReadClaimAsync` exposes the actual live owner/display name and lease only under current board/card access, without exposing a session handle.

## Independent column capabilities

General column visibility/mutation access remains a prerequisite. For bots, claim-source and move-destination selections additionally narrow an explicit board Contributor grant:

- Claim-next uses **ClaimSource** capability.
- Bot card creation checks **MoveDestination**, including when creating in Ready.
- Finish checks **MoveDestination** for its destination. No cross-board move is allowed.
- In-place release needs no move-to-Ready capability.

The capability selections are independent `all` or `selected` sets of stable IDs; empty selected grants nothing and new columns never expand a selection. `ColumnSelection(All, Columns)` represents explicit changes. Omitting a capability update preserves its previous restriction; creation defaults to all within the existing general-column scope. Changing a grant requires its current administration revision. Current visibility is also checked for every resource returned by a replay, including each returned column snapshot.

## Transaction, time and replay safety

SQLite remains the concurrency authority. Handles, grants, original ownership, leases, ordering and expected revisions are read and checked inside the same transaction as writes. Rejected application policies roll back preliminary writes/maintenance through a real savepoint, while the authoritative clock-floor observation outside that savepoint survives. Exceptions roll back the entire transaction. Expiring old ownership and assigning replacement work can share one change number with distinct event indexes.

Fresh activity that actually changes persisted LastActivity receives one global change/audit entry when no other application mutation already supplies the change. Same-instant no-ops, pure replay and clock/result bookkeeping alone do not advance the business sequence. Context issuance and processing commands are separate transactions; clients can reuse one valid context with many independent nonces. No-work can update authenticated session activity without creating card history.

Timestamp engineering choice: keep **INTEGER UTC milliseconds**, captured once through the provider's injected TimeProvider after acquiring the transaction. All checks and writes use that transaction instant. Independent SQLite time defaults would introduce another time observation and undermine deterministic expiry/clock-rollback tests; SQLite has no dedicated date/time storage class. See [SQLite datatypes](https://www.sqlite.org/datatype3.html#date_and_time_datatype). Time values are server-authoritative, never client-supplied.

Denied context issuance commits the observed clock floor before returning its authorization failure. A rollback of wall time therefore cannot revive a handle previously rejected as idle. Shared session validation uses the persisted window or a live owned lease, including when an established worker invokes core board commands.

Replay hashes explicitly bind operation/version, normalized input and actual session instance. Original session start uses a bootstrap binding; subsequent name reuse cannot inherit its handle or claims. Replay results disclose historical revisions/claims, not proof of current ownership. Resume retrieves current session/claim state; start/replay projection reports current session status. Existing-resource revisions remain independently bound to resource/domain/generation.

All stored result payloads are now AES-GCM protected with a purpose-separated key derived from the durable operation key ring. Associated data binds scope, complete operation identity and canonical input hash. The clear handle exists only in the authenticated result, never the session row or plaintext replay payload. Cross-operation ciphertext swaps and tampering fail authentication without re-executing. Keep all required keys until their promised windows expire. Key material and replay/session state remain excluded from portable snapshots.

## Schema and deployment boundary

Schema **2** adds per-session idle windows, independent capability selections, immutable completion records and original worker/session attribution on history/audit. The migration delta is defined separately, but current initialization applies schema 1 plus the delta only to an empty database. Existing schema-1 databases are deliberately refused: a real upgrade requires the Phase 6 pre-upgrade snapshot/maintenance gate. Use disposable proof data in these early milestones; do not delete a real database to bypass the refusal.

The production host remains the public Phase 0 shell/health: readiness **503**, domain API/MCP routes **404**. The engine is ready for Phase 3 trusted human identity/setup wiring and Phase 4 OAuth/MCP integration. No development login, first-user Admin, OAuth-server library, fake production actor or real-client support claim was introduced. The test actor/clock/failure fixtures are in the test executable and excluded from host publish.

## Verification

Final commands:

```sh
bash src/Build/build.sh
bash src/Build/verify.sh
python3 src/Build/test-apple-containers.py
```

Fresh official LTS resolution retained SDK **10.0.405**, ASP.NET **10.0.16**, net10.0; SQLite engine **3.54.0** and the locked package closure are unchanged. Single-node builds with build-server reuse disabled avoid intermittent host MSBuild worker startup failures; compiler errors and every proof still fail verification normally.

Both macOS arm64 and Linux ARM64 passed:

- **84 worker assertions**, **65 Phase 1 SQLite assertions**, and the **8 original envelope checks**.
- Required races: two workers/one card; multiple workers/full column; one session/two boards; tag/rank versus claim; renew versus finish; recovery versus finish; end versus reassignment. No duplicate ownership, false no-work from contention or claim resurrection.
- Independent source/destination grants, current permission revocation, named attribution, exact expiry, idle cleanup/live-owner protection, timing-policy increase, denied-issuance clock rollback, activity watermarks and stale/changed content/lease behavior.
- Real trigger-induced finish rollback, savepoint rejection rollback, original no-work replay, encrypted payload swap/tamper rejection and a fresh child process recovering the original handle using only durable database/key files.
- Locked build **0 warnings/errors**; OpenAPI/MCP/semantic compatibility checks; frontend type/production build and publish; npm audit **0 vulnerabilities**.

Apple Containers also passed filtered-context/symlink checks and hardened non-root/read-only/zero-capability execution with 2 CPUs, 512 MiB, nofile 1024/nproc 128, actual 64 MiB scratch plus negative-write checks, HTTP smoke and stop/start. Final image index: `sha256:c4bfe6fc0b303f04aee52e6cc31c5b5ab17c481f1fe78bfb83da43bffb87e757`; the runner retains the historical `personaltaskboard:phase0` tag. Temporary application containers and staging were removed; the shared builder remains available.

NoNewPrivs=0/Seccomp=0 and OS-image scanning limitations remain as documented in the container security review. No performance benchmark, mounted-volume durability/WSL2, real identity-provider sign-in, OAuth refresh or snapshot/restore certification is implied. See [Phase 2 review](phase-2-review.md) for corrected findings and the final review boundary.
