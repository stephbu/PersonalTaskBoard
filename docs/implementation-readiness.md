# Consolidation review and implementation readiness

Reviewed 2026-12-15. No application implementation or live client tests have been performed. This review reconciles the accumulated decisions; it does not add product scope or approve new dependencies.

## Result

The product direction is coherent and sufficient to begin local schema/interface design, scaffolding and focused proofs. One user-facing recovery gate remains before its affected OAuth flow can be enabled; the expired-operation policy is now resolved and needs an engineering contract implementation. G2 is resolved: MCP is bot-only, while humans use the UX through the API. G3 is resolved: human Contributors may edit/move unclaimed cards directly. G1 is resolved as a policy and requires verifiable-expiry request design; G4 needs client/security evidence before a recovery decision. None requires choosing a separate identity service or revisiting the agreed stack.

## G1. Resolved policy: reject expired operation IDs

**Gap:** results expire after 24 hours. Once a result is deleted, a bare operation ID cannot reveal whether a request is new or an old successful operation being retried. An expired start result must not create an accidental new session; a reused worker name must not let an old handle operate on new work.

**Confirmed:** explicitly reject expired operation IDs, even after replay results are purged; never rerun them as new mutations. Clients reconcile current state before issuing a new operation. **Engineering work before publishing mutation schemas:** define a bounded operation-ID acceptance/issuance contract and expired/unknown outcomes, with verifiable server-authoritative expiry independent of result retention. Keep the guarantee finite and explicit; do not promise indefinite deduplication from 24-hour records. Require clients to reconcile uncertain older requests rather than blindly execute them. Bind claims to the actual session instance as well as principal/normalized name, while preserving replay scope across credential refresh. Old replay records never make an expired/ended session active.

**Proposed engineering approach:** timestamped or server-issued operation envelopes with a verifiable acceptance window and retention covering that window, plus the existing stored canonical-input/result checks. Select the concrete approach against the configurable retention policy and client ergonomics during API design. Do not keep unlimited tombstones silently or use ordinary UUID absence as proof of a new operation.

This does not reopen the agreed worker-name/session model or add another user-visible worker identity.

## G2. Resolved: bots use MCP; humans use UX/API

**Confirmed:** MCP is bot-only. Humans act through the web UX backed by the HTTP API. Do not expose human-only recovery, protected overrides, configuration, or snapshot operations as MCP tools. No MCP-to-browser confirmation scheme is needed.

Shared services still enforce the same domain policy. Trusted authentication/grant context distinguishes a direct human from a bot; an Admin scope, worker name or caller-supplied flag cannot convert a bot into a human. Human Contributors can organize columns and board settings within their access; Contributor bots cannot. Explicit exceptional bot administration, if enabled, is limited to bot-permitted capabilities and never overrides human-only rules. Do not issue broad administrative bot credentials merely because their owner is an Admin.

## G3. Resolved: human Contributor card rights

Human board Contributors may edit titles/descriptions and move unclaimed live cards without taking a worker claim. Existing claimed-card protection remains: other actors cannot change protected content/column without an explicit human-Admin override and required reason. Contributors cannot delete/restore cards. Contributor bots retain the stricter rule: own live claim required for protected edits/moves; creation/tagging/reranking need no claim.

## G4. Refresh-token reuse recovery

**Settled:** separate token families per client connection, serialized refresh per connection, rotation on successful use, configurable 30-day idle expiry and no absolute expiry. Reused tokens never issue another pair; unrelated connections are not automatically revoked.

**Gap:** automatic family recovery/revocation was deliberately deferred. Client testing can reveal accidental races and shared stores, but the selected security profile still constrains acceptable behavior. [RFC 9700 section 4.14.2](https://www.rfc-editor.org/rfc/rfc9700.html#section-4.14.2) describes revoking the active refresh token after detected reuse when rotation protects public clients. Merely rejecting the old token while allowing the active compromised lineage to continue is not the same replay defense.

**Gate:** test refresh concurrency, lost-response retry and credential sharing with Codex CLI first. Then choose a standards-compatible recovery policy for the affected connection; do not claim OAuth conformance or enable that refresh flow until resolved. Do not silently adopt a grace window, sender-constrained token system or an OAuth library to avoid this decision.

## Contradictions corrected during consolidation

| Earlier ambiguity | Consolidated boundary |
| --- | --- |
| All mutations require custom operation IDs | Domain API/MCP mutations do. Standard OAuth requests use their own code/refresh replay protection, not custom client fields. |
| Principal + worker name was the only ownership key | Names remain the visible owner, but claims also bind to the original session instance; name reuse never inherits work. |
| Worker must always have an independent credential | Shared identity is allowed; unique normalized session-stable worker names provide attribution within one trust boundary. |
| Squad registry and memberships in the domain | External; Kanban knows identities, worker names and routing labels only. |
| Whole-card revisions conflict with every heartbeat/edit | Content/state, metadata, lease and column-order revisions are separate; finish checks only relevant current state. |
| Release returns to New/Ready | Release preserves column/rank. Finish-and-move explicitly returns to Ready. |
| Keycloak/OpenIddict or another issuer still needed selection | In-process, first-party-first application-owned OAuth is the working direction; no embedded server library by default. |
| JWT validation/JWKS presented as baseline | Kanban access tokens are opaque and stored/hashed; upstream Google identity verification is separate. |
| Proxy and public ACME required at first startup | Localhost HTTPS first, direct Kestrel supported, no authentication bypass. Public ACME/ingress later. |
| Human-only operations available to delegated Admin tools | Not automatically. MCP is bot-only; humans act through UX/API. Trusted actor context enforces the boundary. |
| Snapshot equals raw database copy | Consistent sanitized export; credentials/keys/handles excluded. Restore uses a new generation and invalidates stale state. |
| Snapshot retention also trims journal | Snapshots: 28 days plus newest safeguard. Journal/history/audit: indefinite preservation. |
| Runtime selection and frontend remained proposals | ASP.NET Core, build-time .NET LTS, React/TypeScript/Vite, Docker, provider-backed SQLite are agreed. |

## Implementation details that do not need another product questionnaire

Choose conservative, documented defaults and verify them in code:

- Request schemas/HTTP subresources, precise error mapping, limits for tags/notes/links/uploads, pagination cursors and Unicode normalization.
- Provider transaction boundaries/indexes, contention backoff, bounded reads, snapshot staging and safe activation. All must preserve the agreed atomicity contracts.
- Token-endpoint authentication encoding and explicit client callbacks, safe pending-authorization storage, hash/entropy choices, rate limits, CSRF and transport routing. Derive exact requirements from the selected clients and standards.
- Daily schedule time/timezone, restart catch-up, local snapshot-provider default and bounded cleanup retries. A local snapshot on the same volume is not off-volume disaster recovery.
- Minimal configuration resolution and validation. Define which behavior settings allow board overrides; security and secrets remain deployment-controlled.
- Coherent LTS release discovery/target-framework selection and build metadata. Floating framework versions cannot mean mismatched SDK/runtime or untested package upgrades.
- OTel export packages/configuration, redaction, low-cardinality metrics and exporter failure isolation. No mandatory collector.

These are design/test tasks, not reasons to reopen agreed choices. Raise a concrete incompatibility if a sensible implementation cannot preserve the contract.

## Inputs needed during setup, not to start scaffolding

Google OIDC client registration/secret; verified owner issuer/subject and label; chosen localhost port and trusted development certificate; initial board name. Never infer owner authority from an arbitrary email or display name. A safe identity-discovery helper must work without granting board access before owner configuration.

For performance tests choose concrete fixtures representing the agreed tens of workers/thousands of cards; do not invent a throughput guarantee. Physical touchscreen size/scaling is a later UX validation input, not a request to change the OS-independent Chrome/Edge target.

## Later deployment gates

Azure service and SQLite-compatible durable local disk; public domain/canonical issuer/resource and OAuth callback re-registration; ACME helper/challenge/certificate reload; M365 tenant, packaging and public connectivity. Keep localhost and public deployments' identity/issuer changes explicit rather than silently reusing callbacks/tokens. These do not block the initial local milestone.

Owner transfer, whole-board deletion/archive, history archive tiering, other storage providers, stdio, offline writes and multiple replicas remain deferred. Do not accidentally implement them while closing local gaps.

The executable phase breakdown and acceptance gates are in the [implementation plan](implementation-plan.md).

## Delivery sequence and evidence

1. **Domain and persistence proof:** schema, common service contracts, SQLite provider, state/metadata/lease/order revisions, G1 session/retry design. Make ETag-like optimistic concurrency a first acceptance gate: run real database races proving atomic version checks/update, no stale overwrite or Admin bypass, independent revisions and correct conflicts for each provider, before adding UI/client convenience. Operation-ID replay is a separate guarantee.
2. **Authenticated local vertical slice:** Google sign-in and owner setup, private board, in-process OAuth, official MCP HTTP endpoint, worker start/claim/renew/finish through Codex CLI. Close affected G4 and enforce resolved G2/G3 before enabling those operations; no fake development login.
3. **Touch UI and administration:** React/Vite assets served by ASP.NET, board navigation/QRs, cards/search/ranking/history, roles/invitations/configuration, deletion/restore, explicit human controls.
4. **Operations and portability:** snapshots/import/export/Azure Blob provider, scheduling/retention/failure behavior, health/OTel, upgrade gates, Docker Compose/WSL2 and disk-layout verification.
5. **Client and internet rollout:** Codex desktop and GitHub surfaces; then public TLS/Azure and M365 proof. Record supported versions and unsupported combinations.

Each phase has inspectable outputs and focused tests. No scaffolding, packages, OAuth implementation, migrations or deployment have been created by this documentation review.

Dynamic client registration is excluded. Phase 5 simplifies explicit registration through Connect AI Agent. Phase 8 assesses CIMD compatibility with hosted clients.
