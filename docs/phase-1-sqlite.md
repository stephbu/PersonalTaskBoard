# Phase 1 — SQLite transaction foundation

Implemented and verified 2026-12-16 against the Phase 0 milestone `f5bfe86`. Pre-commit review and verification completed; see phase-1-review.md and Git history for the committed boundary. Phase 2 worker-session/claim orchestration has not started.

## Application and storage boundary

`BoardApplication` implements core board creation (empty Ready/Doing/Done columns), card creation/direct read, bounded board/card queries, protected content edits, tags, anchor ranking and human-Admin board-grant mutations. `MutationPipeline` supplies common authenticated scope, canonical-input/replay handling and atomic result/history behavior. The typed `IBoardStore` / `IBoardTransaction` interfaces replace the unused Phase 0 transaction sketches. Transport adapters must call these application services; they must not reproduce policy or access SQLite tables.

An actor is trusted authentication output, never deserialized caller authority. Direct humans carry their original human-session ID; workers carry principal, normalized name and actual session instance. The configured installation administrator is recognized only on the direct-human path. Bots, including one using the same principal as that owner, require explicit grants. Disabled identities and current board/column grants are checked in the transaction, including before replay. Ordinary bot protected edits require the original active session's live claim. The host still exposes only shell/health, with readiness 503: real Google/OAuth/session-handle authentication is later work, not bypassed for this library proof.

### One atomic mutation

1. Open a new unpooled SQLite connection and acquire `BEGIN IMMEDIATE` before policy reads. SQLite supplies cross-connection locking; there is no process-level mutation lock.
2. Read installation generation and trusted server time; reject time below the durable observed-time floor. Advancing the floor is operational bookkeeping and does not allocate a business change number.
3. Verify the signed finite operation context against generation, trusted scope and current time. Check current identity/grants. Compare the stored canonical hash before resource revision predicates so a successful replay can return its original historical result.
4. Require current resource/domain/generation revisions, current ownership/lease where applicable, and conditional SQL updates. Explicit human Admin override still needs current content and lease revisions and a reason.
5. Advance affected revision domains only. For a state change, allocate one installation change number, append indexed immutable history and audit, and persist the successful result with its original deadline. No-op/no-work results are retained without advancing the change number.
6. Commit before returning. Any exception rolls back state, ordering, sequence, history, audit and result together. Failed/rejected commands do not reserve operation identities.

Microsoft.Data.Sqlite performs synchronous database work, so the provider runs each owned connection/transaction on a task. BUSY/LOCKED retries the whole transaction up to three attempts, using a one-second SQLite timeout and 10/20 ms inter-attempt delays. Exhaustion becomes typed `Contention`, distinct from stale preconditions and no-work. Cancellation is checked before work and commit; native busy waits are bounded by their timeout. External side effects are forbidden inside retry callbacks. See Microsoft's [transaction](https://learn.microsoft.com/dotnet/standard/data/sqlite/transactions) and [busy-error](https://learn.microsoft.com/dotnet/standard/data/sqlite/database-errors) documentation.

## Schema and revision decisions

Schema version 1 covers installation generation/change sequence/clock floor; identities; boards/columns; board and selected-column grants; cards/tags; sessions/claims; operation results and key-issuance deadlines; immutable history/audit. Foreign keys are enabled. Unique indexes establish one Ready/Done per board, one active normalized worker name per principal, one live claim per card and installation-wide live worker capacity. Phase 2 must retire expired claim rows inside its atomic selection transaction before enforcing live capacity; a partial index cannot encode moving server time.

Content/state, metadata, lease, column order and administrative revisions are independent counters, bound to generation/resource/domain. `RevisionCodec` provides versioned opaque encoding; absent/wrong-domain/wrong-resource/old-generation expectations fail without partial effects. Global journal numbers are separate. Claim lifecycle revisions live on the claim, not card content.

Ranking uses signed 64-bit integer gaps and anchor IDs. If a gap is exhausted, internal compaction preserves current relative order; only the requested moved card's metadata and its column-order revision change. New cards append at lowest priority. Keyset card cursors bind column, generation/order revision, rank and stable ID; ordering changes explicitly invalidate them. Board queries use bounded ID cursors. Default page size is 50, maximum 200. History has a monotonic internal event ordinal in addition to generation/change/event-index labels; paging by ordinal cannot skip the remaining entries in a multi-event transaction. Current column restrictions and deleted-card visibility also filter history. HTTP/MCP adapters will encode their public history cursor from this typed position.

Initial schema creation is transactional and may initialize only an empty database. Version 1 reopens without a migration; unknown tables or unsupported schema versions are refused. No existing-installation schema upgrade is implemented. Pre-upgrade sanitized snapshot/exclusive-maintenance safeguards remain Phase 6 prerequisites. Authentication token/consent tables will be added before the Phase 4 issuer flow; no token issuance or OAuth-server dependency was added here.

## Finite operation windows and security state

Operation identity is scope + context fingerprint + independent nonce. Canonical hashes include command/version, normalized semantic fields, expected revisions and actual worker-session instance. Thus credential/context refresh with the same original session can replay, while a reused name with another instance conflicts. Ended sessions cannot perform fresh mutations; an original historical replay does not reactivate them or change a replacement session.

`OperationKeys.LoadOrCreate` atomically publishes a cryptographically random, owner-only key file in a configured private durable key directory. It reloads that file across restart. Key material stays outside the exportable database. Context issuance uses the transaction's observed time and records the maximum promised deadline for its signing key. No key-rotation workflow is claimed; retain verification material for every still-valid issued window.

Result rows retain their original signed deadlines, never a recomputed current setting. SQL triggers prohibit result updates and early deletion; cleanup deletes only rows whose deadlines have passed under the same durable clock floor. A purged result cannot make an expired context new again. History/audit reject UPDATE/DELETE. Unix database and key-file permissions must be owner-only. Portable snapshots must exclude keys, operation results, active sessions/claims and future authentication secrets; sanitized export/restore itself remains Phase 6.

## Dependencies and versions

- .NET LTS freshly resolved from the official release index: SDK **10.0.405**, ASP.NET runtime **10.0.16**, **net10.0**; exact base-image digests and resolution source/revision are in `src/Build/stack.json`.
- **Microsoft.Data.Sqlite 10.0.16**: the first-party SQLite ADO.NET adapter. Its lockfile closure is Microsoft.Data.Sqlite.Core **10.0.16** and SQLitePCLRaw core/bundle/provider/native library **2.1.14**. The actual loaded engine reported **SQLite 3.54.0** on macOS arm64 and Linux ARM64.
- No ORM, generic framework stack, identity server, embedded OAuth-server library or extra test framework. The existing executable proof runner uses real temporary SQLite files; SQLite is not mocked.

## Acceptance evidence

`PhaseOneProof.cs` exercises the same `BoardApplication` / `MutationPipeline` / `IBoardStore` boundary intended for production adapters. Races use a two-party barrier and separately created provider/application instances; every transaction has a fresh unpooled connection. Tests inject a controlled `TimeProvider`. Fixture identities/sessions/claims and injected failure triggers exist only in the test assembly, which is not published with the host.

| Mandatory gate | Passing evidence |
| --- | --- |
| Competing changes, same revision | Exactly one content mutation commits, one returns stale; one revision/change advance, no lost update. Concurrent independent content/tag domains both commit and preserve each other's data. |
| Missing/wrong-domain/old-generation, including Admin | Missing, wrong domain/resource, stale and old-generation revisions leave state/history/audit/results unchanged; stale Admin claim lease cannot clear ownership. |
| State/history/result rollback | Real SQLite BEFORE INSERT triggers fail history and then result insertion. Both cases roll back the complete transaction; the same original operation can succeed after removing the fault. |
| Concurrent replay, changed inputs and purge | Identical concurrent identities commit once and return one replay; changed canonical inputs conflict. Successful no-work persists without a change. Early purge is rejected; valid expiry after cleanup cannot re-execute. |
| Independent revisions/journal across restart | File-backed provider recreation and a fresh child process reload the database/key ring and confirm unchanged content/metadata revisions and journal number. Retention changes and durable clock rollback tests pass. |

Additional checks cover current authorization before replay, disabled identities, selected-column/deleted-card history, human/bot distinction, original worker ownership, Admin override reason attribution, canonical session-instance binding/name reuse, no-op sequencing, immutable history/audit, real rank compaction, stale cursors and real writer-lock contention without stuck reservations.

## Verification commands and outcomes

- `bash src/Build/build.sh`: fresh coherent LTS resolution, locked build, proof runner, contract compatibility checks, frontend type/production build and host publish passed. Final code was rechecked with `bash src/Build/verify.sh`: **0 warnings/errors**, **62 SQLite assertions**, the **8 original envelope checks**, unchanged OpenAPI/MCP/semantic baselines and frontend audit **0 vulnerabilities**.
- `dotnet list PersonalTaskBoard.sln package --vulnerable --include-transitive` using the isolated SDK and NuGet source: **no known vulnerable packages** reported for all four projects. This is package-metadata coverage, not OS-image vulnerability certification.
- `python3 src/Build/test-apple-containers.py`: **passed**: all **62 SQLite assertions** and the **8 original envelope checks** inside the Linux build stage; non-root UID 1654, zero capabilities, read-only root, 2 CPUs/512 MiB, nofile 1024/nproc 128, actual 64 MiB scratch and negative writes, HTTP smoke and stop/start checks all passed. Final image index: `sha256:0e5fc3e0ea5fc9d37987e75ff9491e939b3e21faeac5eaf11f645ee2f911d7d6` (the runner retains the historical `personaltaskboard:phase0` tag). The temporary app container was deleted; shared builder remains running. Runtime NoNewPrivs=0/Seccomp=0 limitations are unchanged from the security review. Context/symlink security regressions and the actual source-context canary audit remain enabled. SQLite tests execute inside the Linux build stage, including the child-process restart proof; the production host still serves only the shell/health.

No benchmark or throughput promise is made. No real Google sign-in, worker tool flow, durable host-volume/WSL2 proof, OAuth refresh, snapshot restore, or production upgrade certification is implied. Those remain their documented phase gates. Phase 2 must add authenticated bootstrap context issuance for session start without requiring an already-active worker handle, plus transactional handle validation/activity updates. No start/bootstrap flow is claimed here.

Next: Phase 2 named sessions and atomic claim/renew/release/finish/recovery races, reusing this mutation pipeline and transaction seam.

## Pre-commit review

The [two-axis review](phase-1-review.md) fixed transaction-time expiry validation, explicit canonical operation identity, and historical replay visibility after a location change. The proof now has 65 SQLite assertions. See the review and Git history for the final committed boundary.

## Phase 2 follow-up

Phase 1 was reviewed and committed as d962db4. This file preserves that milestone; current schema, worker behavior and additional proofs are documented in [phase-2-workers.md](phase-2-workers.md).
