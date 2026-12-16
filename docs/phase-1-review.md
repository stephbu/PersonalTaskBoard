# Phase 1 pre-commit review — 2026-12-16

Boundary: uncommitted Phase 1 since f5bfe86, including added files. Requirements: spec.md R3.4–R3.6 and implementation-plan.md Phase 1. Reviewed against AGENTS.md and the documented transaction/window design.

## Standards

No hard standards violation found. One non-blocking maintainability observation: BoardApplication dispatches the same mutation hierarchy in normalization, authorization and application. Avoid broad refactoring before an actual extension needs it; a shared card-ID accessor/base type can reduce the duplicated selection when extending board operations.

## Spec

Three issues were identified and fixed:

- Envelope expiry used a second clock observation instead of the transaction time recorded in the durable clock floor. Validation now uses tx.Now; a regression gives the envelope a forward-jumped clock and proves the transaction's authoritative observation governs acceptance.
- Canonical hashes did not explicitly name the operation. The pipeline now requires a stable operation discriminator and includes it with version/session/input. Same-shaped requests with different operation names conflict under the same identity.
- Historical result authorization required the card to remain in its original column. Replay now checks current visibility of the original card, without treating an authorized move as loss of access. A moved-location fixture proves an Admin can still retrieve the original result.

Local full verification passed with 65 SQLite assertions plus the eight envelope checks, contract checks, frontend build and publish. Linux ARM64 also passed all 65 assertions and hardened runtime/restart checks; image index `sha256:d4d027e315b180b93ff817efd1b15d161d892d577e55cce2a39beff7b16824ee`. A transient MSBuild worker startup failure produced no code diagnostic; its clean rerun passed.

Summary: Standards — zero blocking findings, one non-blocking dispatch heuristic. Spec — three findings, all fixed with regressions. No open Phase 1 commit blocker.
