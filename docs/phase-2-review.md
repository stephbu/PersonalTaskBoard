# Phase 2 review — 2026-12-16

Boundary: Phase 2 work since reviewed Phase 1 commit d962db4, including added worker contracts/application/provider/proof files. Requirements are spec.md R3.1–R3.9/R4.6 and implementation-plan.md Phase 2. Host authentication and client integration remain later phases.

## Standards

No blocking standards/security finding remained. Handle hashes, purpose-separated authenticated replay encryption, transaction-scoped resolution/grants, gated schema handling and test-only fixtures preserve AGENTS.md boundaries. The suggested negative encryption regression was added: privileged fixture corruption proves payload swaps across operation identities and ciphertext tampering cannot decrypt or trigger re-execution.

## Spec

Four material findings were corrected and regression-tested:

1. Independent claim-source and move-destination grants were missing. Separate stable-ID selections now gate claim acquisition and destination creation/finish; explicit empty/all modes and omitted-update preservation are tested.
2. Denied idle-context issuance originally threw inside its transaction, losing the observed clock floor. It now returns denial internally and throws after the floor commits; rollback-to-earlier-time cannot resume the handle.
3. Recomputing idle expiry from a new larger policy could revive an old session. Every session now retains its original idle window, and shared validation/cleanup use it. A longer policy applies to new sessions only; the old handle remains unusable before cleanup.
4. Historical results containing ColumnInfo lacked separate column visibility requirements. Create/rank/finish results now record every returned column resource. Post-move grant narrowing denies source-column metadata replay; resume also checks current claim visibility and records its card resource.

Final targeted review confirmed these corrections with no remaining material issue in the reviewed deltas. Additional self-review fixed journal numbering for actual activity changes, preserved original display spelling in owner/history attribution, and made preliminary policy failures roll back through a savepoint without forgetting authoritative time.

Summary: Standards — zero blocking findings, one optional cryptographic test added. Spec — four findings corrected, zero open; the most serious were grant-boundary separation and expiry/clock non-revival, both covered by real-SQLite regressions. Final proof results are in phase-2-workers.md.
