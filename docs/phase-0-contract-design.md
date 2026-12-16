# Phase 0 application and provider contracts

Implementation note (2026-12-16): [Phase 1](phase-1-sqlite.md) supersedes the unused C# transaction sketches with the implemented IBoardStore/IBoardTransaction seam. This document preserves the Phase 0 design baseline.

Status: design baseline v1-draft; no domain/authentication endpoints are implemented. Source policy remains spec.md. This document fixes engineering choices for Phase 1 and later adapters.

## Domain and durable schema

Installation(id, restoreGeneration, nextChange); Board(id, name, adminRevision); Column(id, boardId, kind, name, adminRevision, orderRevision); Card(id, boardId, columnId, title, description, deletedAt, contentRevision, metadataRevision, rank, changedAt); Tag(normalizedName, displayName); CardTag(cardId, tag); Identity(id, issuer, subject, enabled, adminRevision); BoardGrant(identityId, boardId, role, adminRevision); ColumnGrant(grantId, columnId); Session(instanceId, principalId, normalizedName, displayName, handleHash, protectedReplayHandle, defaults, lastActivity, status); Claim(id, cardId, principalId, normalizedName, sessionInstanceId, expiresAt, leaseRevision, status); Operation(scope, nonce, canonicalInputHash, protectedResult, committedAt, retainUntil); History(generation, change, eventIndex, resourceId, actorId, eventType, payload); Audit(same ordered identity, restricted payload). Administrative resources (settings, invitations, OAuth registrations/credentials/grants) carry independent administration revisions.

Use foreign keys and unique constraints for live session names and live card ownership. Expired rows cannot be treated as live by an index alone: transactionally retire expired claims before capacity/selection checks. Worker capacity spans all boards. Claim attribution references the original session instance, never a reusable name alone. History/audit preserve original generation after restore; sequence allocation continues in the new generation.

OAuth durable records: pending authorization, hashed one-use code, client registration and exact callbacks, credential lineage, delegated board consent, hashed access token, refresh family and hashed consumed tokens. Secret/key material and protected replay handles are excluded from portable snapshots. No issuer library selected. Refresh issuance remains disabled until G4 passes.

```mermaid
stateDiagram-v2
  [*] --> Active: authenticated start / unique name
  Active --> Active: resume or successful activity
  Active --> Ended: end / release original claim atomically
  Active --> Expired: idle deadline AND no live claim
  Ended --> [*]
  Expired --> [*]
```

```mermaid
stateDiagram-v2
  [*] --> Live: atomic claim-next
  Live --> Live: renew before expiry
  Live --> Finished: finish and move
  Live --> Released: owner release or end
  Live --> Recovered: human Admin + reason + current predicates
  Live --> Expired: server deadline
```

Terminal claims never return to Live; a new claim has a new ID. Disconnect is not a transition.

```mermaid
stateDiagram-v2
  [*] --> Pending: authorization request
  Pending --> CodeIssued: Google identity + consent
  CodeIssued --> Active: consume code + PKCE
  Active --> Active: rotate refresh / G4 gate required
  Active --> Revoked: revoke or selected reuse defense
  Active --> Expired: access deadline / refresh idle deadline
```

## Revision and transaction contract (R3.4/R3.5)

Revision wire tokens are base64url opaque encodings of generation/resource/domain/counter with a version marker; they are not authorization. Counters advance monotonically per resource/domain. Reject malformed, wrong domain/resource/generation and wildcard tokens. Never use journal numbers or time as revisions.

| Command | Required current predicates | Effects |
| --- | --- | --- |
| protected edit | content/state + original live claim when bot/claimed | content/state |
| tags | metadata | metadata |
| rank | metadata + column order + live same-column anchor | metadata/order |
| renew | original session/claim + lease revision + live time | lease |
| release | original session/claim + lease revision + live time | claim lifecycle |
| finish | content/state + original session/claim + live time + destination permission | content/state, claim lifecycle, affected metadata/order |
| recovery/override | direct human Admin + reason + current claim/lease + applicable content | claim lifecycle and affected domains |
| admin resource update | resource administration revision + current authority | administration |

Finish reads current metadata/order within its transaction, preserves tags and does not require cached lease/metadata/order tokens. Session end checks instance and owned claim, never clears a replacement. Creation and claim-next check current containers/access/uniqueness without a selected-card ETag.

The application transaction callback performs: validate envelope; current principal/credential/grants; authorize original result resources before replay; look up (scope, context fingerprint + nonce); compare canonical input or return conflict; evaluate all revisions/ownership/time; conditional mutation; allocate one change sequence if changed; append indexed immutable history/audit; store success/no-work with original deadline; commit. Return results only after commit. Pure replay/no-op/read allocates no sequence and does not extend activity/deadline. Rollback removes all writes including result. No failed-command reservations. Unique operation-key contention must retry the whole transaction and observe the winner. Bounded contention retries return contention, never no-work. Authorization reads and writes share the same isolation boundary. SQLite Phase 1 uses independent connections and real database transactions, not process locks.

The C# transaction seam is intentionally a draft subset for the first card mutation proof. Claim-selection, rank, grants and consistent-export primitives must be added as complete transaction operations when implemented, with the same conformance requirements. No generic CRUD or speculative second provider.

## Finite operation windows

Authenticated issuance returns an HMAC-SHA256 context containing version, key ID, restore generation, trusted scope, issued-at and expiry in UTC seconds. Clients combine it with a new independent 128-bit random hexadecimal nonce for each logical operation. The context may serve several nonces. Operation identity is the entire context plus nonce, keyed by scope + SHA-256(context bytes) + nonce; a replacement context cannot extend an existing operation identity. Clients retry the original pair verbatim. Scope is an unambiguous server encoding of principal + normalized worker name for workers, or principal + direct human session instance. Bootstrap issuance for start accepts a name after authentication, normalizes it and derives scope; it creates no worker session and does not take over a name. Subsequent issuance validates the original handle/session. Issuance never uses caller-supplied principal authority. OAuth endpoints carry no custom envelope fields.

Default context lifetime is 24 hours, configurable 1 minute–7 days. Verify signature, generation, scope and server time BEFORE looking up any result; exact expiry is rejected. Store the result until the signed expiry, even if unused time has elapsed before first submission. Return this original deadline on success/replay. Cleanup deletes only at/after row retainUntil. Retention decreases apply only to newly issued contexts: old results and old verification keys must survive the maximum already-issued deadline. Increases cannot extend old contexts. Persist the key ring under /data/keys across restarts; preserve old keys until all contexts they signed expire. Clock must be trusted UTC; backwards clock movement blocks issuance/mutations until the persisted observed-time high-water is recovered, rather than reviving expired envelopes. Phase 1 must persist/enforce that clock floor with the transaction.

No lookup-row absence establishes freshness. After purge, expiry is still cryptographically verifiable; a valid in-window absent nonce is a new operation. Early result deletion is a storage invariant violation and must fail readiness, not silently weaken deduplication. Restore changes generation before becoming ready, discards active sessions/claims/replays, and never imports signing keys. Old envelopes fail even if the host retains its keys. Unknown key/signature/scope is invalid_envelope; valid expired context is operation_expired. Clients reconcile state before issuing a new operation after uncertain expiry. External side effects are outside this guarantee.

Executable proof uses an injected TimeProvider, persisted-equivalent key ring and no result table to cover expiry after purge, exact boundary, restart, retention decrease/increase, scope, tampering and generation changes. It is not the Phase 1 persistence/concurrency proof.

## HTTP and MCP encoding

HTTP content/state uses `/api/v1/cards/{id}/content`, tags `/metadata`, renew/release `/claims/{claimId}`: their strong ETags map to If-Match. Rank uses metadata If-Match and explicit expectedColumnOrderRevision; finish uses content If-Match and current claimId/sessionHandle, no lease precondition. Recovery uses lease If-Match plus expectedContentRevision when editing. Administrative subresources each expose their own ETag. Mutations carry operationContext and operationNonce in JSON. Weak/multiple/wildcard If-Match values are invalid. Binary snapshot upload/download is HTTP-only after human authorization and a bounded transfer grant; control commands are separate JSON operations. Paths/URLs from users never grant arbitrary server file access.

| Shared outcome | HTTP | MCP domain result |
| --- | --- | --- |
| missing precondition | 428 | missing_precondition |
| stale/domain/generation mismatch | 412 | stale_precondition |
| unauthenticated | 401 | transport authentication challenge |
| forbidden | 403 | permission_denied |
| no work | 200 | no_work + retryAfterSeconds (default 30) |
| already processing | 409 | already_processing |
| operation inputs changed | 409 | operation_conflict |
| expired context | 410 | operation_expired |
| invalid envelope/input | 400 | invalid_envelope / invalid_input |
| bounded storage contention | 503 + Retry-After | contention + retryAfterSeconds |
| ended session/lost ownership | 409 | session_ended / ownership_lost |

All successes return replayed, committedAt, retainUntil and relevant resulting revisions. Replay revisions describe the historical result, not necessarily current state. Queries use bounded opaque cursors, 50 default/200 maximum; history order is generation/change/event index. Reconcile cursor invalidation explicitly on ordering changes.

## Canonical inputs and bounds

Envelope/context/handles are opaque ASCII transport fields, never trimmed/case-folded or logged. Context at most 2048 characters; handles at most 512. Nonce is exactly 32 hex characters and case-sensitive. Worker display names: NFC, trimmed, 1–80 UTF-16 code units, no controls; identity key uses invariant uppercase. Tags NFC/trim/invariant uppercase, 1–80 units, maximum 50 unique tags. Titles/descriptions retain plain text and obey 200/10000 units; notes/summaries maximum 10000, links maximum 20 HTTP(S) absolute URLs of 2048 characters with no userinfo. Validate URLs without fetching.

Canonical operation inputs are typed, versioned UTF-8 JSON with fixed property order, explicit nulls, normalized defaults, sorted deduplicated set fields and invariant numbers. Include operation name/version, all semantic fields, expected revisions, original session instance and effective claim preferences. Exclude transport envelope, nonce, access token and credential ID; scope survives refresh. Hash with SHA-256. Changed defaults on retry use the original stored effective inputs; do not re-resolve session defaults before replay comparison. Adapter tests must compare the same canonical bytes across HTTP/MCP.

## Application versioning

HTTP v1 uses /api/v1. MCP v1 uses /mcp, stable names, initialize serverInfo version plus `_meta["com.personaltaskboard/application-contract"] = "1"`, and a read-only `contract_info` tool returning the version/schema digest. This is separate from SDK/protocol negotiation. A breaking v2 runs in parallel at /mcp/v2 with separately registered tools and an explicit client migration guide/retirement notice; /mcp stays v1 until explicitly retired. OAuth issuer/resource changes require explicit registrations, not an implicit contract-version switch. Snapshot/storage versions advance independently.

Draft JSON schemas live in contracts/v1. Required fields, error meanings, identity/session ownership and operation behavior are compatibility protected, even if JSON shape is unchanged. The compatibility check compares a frozen baseline and semantic policy manifest; breaking diffs require a new version plus migration. Phase 4 must prove SDK metadata and real client behavior; draft registration is not live MCP support.
