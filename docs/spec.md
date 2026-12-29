# Personal Kanban — Requirements

Consolidated 2026-12-15. Implementation has not started. This document states the agreed product direction; **proposed** items are implementation defaults, not new user decisions. Routine limits and tuning should use sensible documented defaults rather than require more setup.

Supporting documents: [implementation plan](implementation-plan.md), [OAuth](oauth-contract.md), [operations](operations.md), [container disk layout](container-disk-layout.md), and [remaining gates](implementation-readiness.md). Earlier conversational proposals are superseded by these consolidated documents. Requirement IDs are retained even where their display order changes.

## 1. Product, ownership, and scope

**R1.1 — Purpose.** Help an individual capture, prioritize, and progress work with their agents/squads. The product is not specific to a named person.

**R1.2 — Interfaces.** Provide an API-first rich web UI, HTTP API, and MCP over the same services/data. MCP uses the official C# SDK and Streamable HTTP for local and internet hosting; stdio is deferred.

**R1.3 — Hosting.** Support self-hosting and cloud hosting from the same Docker application image. Start locally; Azure is the first documented cloud target. Cloud service selection is later deployment work.

**R1.4 — External squads.** Squad creation, hierarchy, membership and orchestration are external. Kanban stores authenticated identities, named worker sessions and descriptive/routing labels only. No squad registry, membership editor, coordinator lifecycle, agent launcher or automatic permission inheritance.

**R1.5 — Routing hints.** Labels/tags may suggest a squad, worker or skill. They never grant permissions, reserve work or transfer claims. The same installation-wide labels may be used across boards, but each identity still requires board access.

**R1.6 — Multiple boards.** One personal installation supports multiple named boards in persistence, services, UI/API/MCP. No singleton-board assumptions or hosted multi-tenancy. The configured owner initializes one empty board with Ready, Doing and Done, no sample cards; initialization is idempotent. Doing is only the initial intermediate state name, not a routing tag or fixed workflow stage. Users may rename it and organize freely named intermediate states.

**R1.7 — Addressing.** Each board has a stable ID, readable name, direct URL and QR code. Renames preserve URLs. Proposed route: `/boards/{boardId}`. Links identify boards and never grant access; preserve authorized destinations through sign-in using a configured canonical base URL.

Board entry refinement (2026-12-29; planned Phase 5B): a signed-out visitor to home or a board is offered Google sign-in, preserving the board destination when present. A signed-in visitor without board access is offered an in-app request for Admin approval rather than another sign-in prompt. Home has no board-targeted request action. A service/loading failure must not be presented as proof of missing authentication or permission. See [board entry and access requests](board-access-requests.md).

**R1.8 — Client rollout.** First prove the local API/OAuth/MCP flow with Codex CLI; then Codex desktop, GitHub Copilot in VS Code, and GitHub Copilot CLI. Microsoft 365 Copilot follows internet hosting and tenant integration. Chrome and Edge are web targets; UI requirements are OS-independent. Documentation support is not live interoperability certification.

**Deferred scope:** whole-board deletion/archive/restore, per-board snapshot export, multiple application replicas, hosted multi-tenancy, stdio, direct claim-by-card-ID, offline mutation queues, rich-text/Markdown rendering, attachments, recurring tasks, general notifications and general external integrations. Snapshot blob providers and the named MCP clients are explicitly included integrations. History archive tiering can follow while preserving records indefinitely.

## 2. Cards, columns, and history

**R2.1 — Ad hoc columns.** Columns represent card states; their names are free-form, independently of routing tags. `Doing` is an editable starting example, not a required state name. `state:` searches the actual board-defined names. Three classes: Ready, intermediate and Done. No formal transition graph, mandatory stages or workflow templates. Human board Contributors and installation Admins organize intermediate columns; agents and Readers cannot. Proposed structural default: exactly one Ready and one Done per board.

**R2.2 — Card data.** A card belongs to one board/column, with stable ID, title, optional description, tags and priority rank. Required non-whitespace title: at most **200 characters**; optional plain-text description: at most **10,000 characters**. Render text safely, not HTML/Markdown. Column display order is distinct from card priority. Use UTC timestamps.

**R2.3 — Mutations.** Create, read, edit, move and rerank through common application operations. New cards default to Ready. New/incoming cards enter at lowest priority, preserving existing relative order; reranking is explicit. Human board Contributors may edit titles/descriptions and move unclaimed live cards directly, without a worker claim. Claimed cards retain the existing protections; only human Admins may override with a reason.

**R2.4 — Rework.** Cards may return to Ready after processing. Ready describes availability, not whether work is new. Ready/intermediate are claimable subject to access; Done is not. Done must be reopened into another column before claiming; agents cannot bypass their own-claim move requirement by moving an unclaimed Done card. Human reopening follows board permission policy.

**R2.5 — Done hiding.** Hide unchanged Done cards after **24 hours**, configurable/disableable with global defaults and board overrides. Hiding is filtering, not deletion. Provide include-hidden controls/counts through UI/API/MCP; authorized direct reads still work. Proposed inactivity calculation: later of entry into Done or latest content/tag/state/priority change; reads, polling and operational logging do not reset it. Time-based hiding does not itself mutate data. Reopening removes the filter; edits in Done make the card visible again for the interval.

**R2.6 — Anchor-based ranking.** Expose identical atomic reranking via API/MCP, touch controls and drag. Use `before`/`after` stable card-ID anchors, expected column-order and relevant metadata revisions. Validate card/anchor are distinct, live and in the same column/board; reject stale or moved/deleted anchors. Touch up/down resolves to the same operation. Reranking preserves claims/content and does not move between columns. Numeric storage/compaction is internal.

**R2.7 — Claimed edits.** Authorized priority/tag changes are allowed while claimed, preserving ownership. Other actors cannot change title, description or column. The owning worker may edit protected content and finish-and-move within its permissions. A **human installation Admin** may explicitly override with a nonempty reason: atomically invalidate the current claim, apply the protected edit, revise and audit. Other humans/agents cannot override; stale preconditions cannot clear a replacement claim. The old worker learns ownership loss on its next check; push notification is not required.

**R2.8 — Soft delete/restore.** Admin-only, preserving ID, content, tags and immutable history. Contributors/Readers cannot delete/restore. An active claim must first be explicitly recovered by a human Admin. Deleted cards disappear from normal reads/counts/search/claims; Admins have a separate deleted-card view. Restore unclaimed to the former column at lowest priority, or require an explicit same-board destination if it is gone. Never restore a claim or accept stale mutations against deleted state. No permanent purge initially. Whether exceptional administrative agent grants may delete/restore unclaimed cards is part of G2; normal worker credentials cannot.

**R2.9 — Remove columns.** Ready/Done cannot be removed. Reject intermediate-column removal with active claims. Otherwise require a same-board destination for its cards, and atomically migrate order, clean obsolete legacy grant references, remove the column, revise and audit. Validate claims/order inside the transaction. Proposed placement: append migrated live cards as a group preserving their relative priority. Deleted-card history retains its original references; later restore requires a valid destination if needed.

**R2.10 — History.** Preserve attributed, immutable entries for moves, handoffs, release, recovery, deletion and restore; corrections append rather than edit past entries. Readers/Contributors/Admins read history under board access, except deleted-card history remains Admin-only. Expose newest-first cursor pages of **50 entries** through UI/API/MCP, with Load older. Use a stable event order including generation/change/event index, not timestamp alone. Private security audit details are not ordinary card history. Journal/history/audit are retained indefinitely; future archive storage must preserve retrieval and restore.

## 3. Worker processing and consistency

**R3.1 — Claim next only.** Given a column, atomically select and claim its highest-priority available matching card; if none match, fall back to highest-priority other permitted work. No preferences means ordinary priority. Exclude active claims and unauthorized work first. Selection and assignment share a transaction; concurrent workers never receive the same live claim. Distinguish no-work, already-processing, permissions and storage contention. No-work returns immediately with a configurable **30-second retry suggestion**; workers may jitter. Each fresh polling attempt needs a new operation ID; replaying the old ID returns its original empty result.

**R3.2 — Owner and capacity.** Workers may share an authenticated identity. Each supplies a unique human-readable name, such as `Quality-1` or `FrontEnd`, stable for its session. Trim whitespace and use locale-independent case-insensitive canonical names; preserve display spelling. The external system guarantees uniqueness. At most **one unexpired claim per principal + worker name across the installation**, enforced transactionally across boards. Bind each claim to its original processing-session instance too; reusing a name cannot inherit old work. Normal renew/release/finish require the original session/owner, current claim ID, live lease and permissions. Shared credentials remain one trust boundary, not cryptographically isolated workers.

**R3.3 — Finish-and-move.** Atomically move to an authorized different same-board column (including Ready or Done), append at lowest priority, clear claim, update order/revisions, and record history/audit and retry result. Optional result summary and optional reference links are independent inputs, saved in the same transaction. Invalid input leaves everything unchanged; replay never duplicates history. Proposed safe rendering: plain-text summary and HTTP(S) links, never automatic server fetching.

**R3.4 — Core optimistic-concurrency contract.** ETag-like concurrency is a mandatory correctness property across UI/API/MCP and every storage provider, not an optional optimization. Use opaque content/state, priority/routing metadata and lease revisions, plus column-order revisions. HTTP uses resource-specific ETags/`If-Match`; MCP has explicitly named arguments. No single full-card ETag may turn unrelated changes into finish conflicts.

| Operation | Required checks | Revision effects |
| --- | --- | --- |
| Edit protected content | Content/state revision; own claim if required | Content/state |
| Tags | Metadata revision and normal permissions | Metadata |
| Rerank | Metadata and column-order revisions | Metadata/order |
| Renew | Original session/owner, claim ID, lease revision, not expired | Lease only |
| Release | Original session/owner, claim ID, lease revision, not expired | Claim lifecycle |
| Finish | Content/state revision, current original session/claim, live lease, destination permission | Content/state, claim lifecycle, affected metadata/order |
| Human recovery/override | Human Admin, reason, current claim/lease and applicable content checks | Claim lifecycle and affected fields |

For existing-resource mutations, reads expose the relevant version token and requests must supply the expected token(s). Compare expected versions, current authorization/ownership, and any live-lease conditions within the same transaction as the state change; never check a version outside the transaction and then perform an unconditional write. State-changing success advances only the affected revision domains and returns their new tokens. Missing or stale preconditions produce explicit errors with no partial effects. Do not allow a wildcard/unconditional overwrite path, including for Admins; explicit human override still has current-version/claim checks. Clients retain edits, reread, and deliberately reconcile after conflict rather than silently resubmitting against the latest token.

Apply the same principle to existing board/column metadata, memberships/grants, invitations and settings using their own relevant revisions. Creation has no prior resource ETag but still validates current container/access/uniqueness constraints atomically. Claim-next deliberately has no client-selected card ETag: its selection and conditional assignment occur on current state inside one transaction. Ending a session likewise checks its current instance and owned claim transactionally, never invalidating a replacement claim.

Revision tokens are opaque, bound to their resource/domain and restore generation, and not wall-clock timestamps, credentials or the installation-wide journal sequence. Time-based lease expiry still requires a current server-time check even if its stored revision is unchanged. Operation IDs address duplicate execution; ETags address competing changes. A successful replay returns the original result after current access checks without applying it again or pretending its original revision is still current.

Finish does not require cached lease/metadata/order revisions. It reads current ordering/ownership transactionally and preserves tags. Heartbeats or priority/tag changes cannot invalidate finish. Concurrent finish/renew cannot resurrect a released claim. Exactly how HTTP subresources expose these revisions is implementation work.

**R3.5 — Provider transaction contract.** Each provider must implement atomic compare-and-update/compare-and-swap semantics for the expected revision predicates and report precondition failure distinctly from storage contention. A provider without this capability cannot be enabled. Conditional writes/transactions enforce selection, ownership, permissions, per-worker capacity, ordering, revisions, history/audit, change sequence and retry results as one consistent commit. In-memory locks alone are insufficient. External side effects are outside the board's exactly-once guarantee.

**R3.6 — Leases, recovery and retry.** Lease **30 minutes**, renew every **5 minutes**, both configurable. Server time governs expiry. Long work may renew indefinitely while authorized/unexpired; renewal sets expiry to now plus duration. Expired claims cannot revive and can be replaced through claim-next. Recovery before expiry is **human Admin-only**, requires a reason, and clears in place preserving rank/column. It never directly reassigns; another worker claims normally. Old claims/sessions cannot complete recovered work.

Application mutations require operation IDs. Successful state changes and their results persist atomically; retain results **24 hours**, configurable, without extending on replay. Identical retries return original results; changed operation/inputs conflict. Keep successful no-work results too. Rejects/rollbacks do not create replay results or stuck reservations. Corrected requests use new IDs. Validate current access before replaying data. Replayed claims are historical results, not proof of live ownership.

Scope domain retry IDs by principal + normalized worker name, or direct-human session; session start has its principal/name bootstrap scope. Bind validation/ownership to the actual session instance even though retry scope survives token rotation. Results disclose replay status/time/retention deadline. After expiry, explicitly reject the expired operation ID; never interpret a purged old result as permission to execute the mutation again. Clients must inspect/reconcile current state before choosing a new operation. Operation identifiers/envelopes must retain verifiable finite-window expiry independently of result deletion; missing result rows alone cannot distinguish expired requests from new ones. Exact encoding/issuance is an implementation-design task, using server-authoritative expiry and preserving the promised original deadline across retention-setting changes; no indefinite replay guarantee or unlimited tombstone store is implied. See resolved G1. **OAuth requests do not require custom application operation IDs**: codes, refresh rotation and protocol errors have their own replay rules.

**R3.7 — Soft tags.** Case-insensitive, trimmed and deduplicated; reject empty normalized tags. Any preferred tag creates a matching tier, then order by column priority; no count-based weighting. Fallback includes work hinting at other squads. This intentionally permits a lower-priority matching card ahead of a higher-priority nonmatch without altering displayed rank. Each claim request may supply tags; omission inherits session default, explicit list replaces it for that request, empty list disables preference. Overrides do not change defaults. Capture effective preferences in the original result so replays remain stable.

**R3.8 — Voluntary release.** Owner releases a live claim atomically in place, preserving column, priority, tags and content, with optional history note. Returning to Ready uses finish-and-move, not release.

**R3.9 — Processing sessions over MCP.** Provide start/resume/end tools and equivalent HTTP operations. Return an opaque handle bound to principal, normalized name and session instance. Every worker-processing call carries it explicitly; OAuth remains required. Do not depend on cookies, custom headers, transport session IDs, a persistent connection or token lifetime. One MCP connection may host several named workers using separate handles. Exclude handles from logs/public history/snapshots.

- Start is operation-ID-safe and returns the original protected handle on retry; different inputs conflict and another ID cannot take an active name. Replay reports ended/expired status without reactivation.
- Resume preserves name/defaults/claims/retry scope across reconnect and token refresh. Lost handles require expiry/recovery, never name-only takeover.
- End atomically terminates the session and releases its owned claim in place, optionally with a note. Never clear a replacement claim. Retry end with its original ID after normal access checks; ended sessions cannot resume/renew/finish.
- Disconnect alone does not end/release. No-live-claim sessions expire after **24 hours of inactivity**, configurable. Successful authenticated worker activity/resume/heartbeats refresh activity; rejects and pure replays do not. Do not idle-expire a live claim owner. Cleanup preserves attribution/history.

## 4. Access and authentication

**R4.1 — Google identity.** Human access, including localhost, uses Google OIDC with validated issuer/subject. A valid Google account is not board membership. No development login/auth bypass or first-user-becomes-admin behavior.

**R4.2 — Configured owner.** Configure `Security:Administrator:{PrincipalName,Issuer,Subject}`; double-underscore environment equivalents. PrincipalName is a label; authorization uses verified issuer/subject. The normal setup identity may be the owner; direct human Admin access covers every board, including new ones. Missing binding denies protected access; provide a safe setup helper/path to discover identity without granting access. Owner cannot be demoted/disabled through the app. Ownership transfer/account replacement is deferred.

**R4.3 / R4.10 — Membership.** Admin manages boards, users, identities and grants through shared services. Human administration uses the UX/API; any explicitly delegated bot-administration operations remain distinct and cannot invoke human-only capabilities. Boards are private to Admins until explicit per-board Reader/Contributor grants. Use single-use invitations for verified email + board + role, Reader by default, configurable **7-day** expiry. Google redemption binds stable identity atomically. Provide copyable links; email delivery is optional. Duplicates/existing members must not silently elevate roles.

**R4.12 — Request board access (planned).** An active signed-in human without board membership can submit and track an in-app request from a board link. Bind the applicant to the trusted Google principal; submission grants no access and does not reveal private board information or confirm unknown targets. A direct human installation Admin reviews the board-scoped queue and explicitly approves Reader (default) or Contributor, or declines. Decision, grant where appropriate, audit and retry result are atomic and revision-checked. Applicants can inspect/cancel only their own requests. Expired/canceled/stale requests, disabled accounts and removed memberships cannot revive authority through an old approval or retry. Agents cannot submit or approve requests. The [Phase 5B plan](board-access-requests.md) defines proposed lifecycle/bounds, tasks and acceptance; no new endpoints are currently implemented.

**R4.4 — Worker identity.** Shared credentials are allowed; normalized unique worker names and principal-bound session handles distinguish processing. Descriptive labels are separate. Permission scope attaches to the authenticated identity/grant, not an untrusted name or tag.

**R4.5 / R4.7 — Capabilities.** Admin is installation-wide; Reader/Contributor are per board. Agents normally get Reader/Contributor; exceptional administration is explicit and cannot satisfy human-only operations. Current permission reductions/revocation affect subsequent requests, including old tokens. Concurrent mutation authorization is checked at the transaction boundary.

| Capability | Human Admin | Human Contributor | Reader | Normal Contributor agent |
| --- | --- | --- | --- | --- |
| Read live cards/history | All boards | Granted boards | Granted boards | Granted boards |
| Create, tag, rerank | Yes | Yes | No | Yes within grants; claim not needed |
| Edit/move an unclaimed existing card | Yes | Yes within granted board | No | No; own claim required |
| Edit own processing content / finish | Within permissions | Within permissions | No | Own live claim required |
| Override/recover another claim | Human only, reason | No | No | No |
| Soft-delete/restore unclaimed card | Admin | No | No | No |
| Organize intermediate columns | Yes | Own boards | No | No |
| Board behavior settings | Yes | Own boards | No | No |
| Global defaults | Human only | No | No | No |
| Whole-installation snapshot/transfer/restore | Human only (system jobs excepted) | No | No | No |
| Users, board memberships, OAuth registrations | Admin | No | No | No |

**R4.6 / R4.9 — Boundaries.** Reader and Contributor grants cover all current and future states on the granted board for humans and agents. There are no state-specific visibility, claim-source or destination grants. A private agent remains bounded by its owner's current board role, its own board role, its authorized board/role ceiling and OAuth scopes. Cross-board moves are forbidden; claim ownership and human-only operations remain unchanged. Previously state-restricted grants become board-wide.

**R4.8 — Labels.** Coordinator/squad labels confer no permissions or ownership. External coordination obeys the same claim and mutation rules as other agents.

**R4.11 — In-process OAuth.** The application owns authorization, token, refresh and revocation endpoints. Use first-party ASP.NET Core/.NET facilities plus narrowly scoped protocol code; no separate identity service or embedded OAuth-server library by default. Present a concrete gap before proposing dependencies. The official MCP SDK and required telemetry libraries are separately selected needs, not a blanket zero-dependency policy.

- Opaque access tokens, secure hashes and server-side records; **60-minute** default lifetime, configurable, with immediate current-state revocation. JWT/JWKS are not required for Kanban access tokens.
- Explicit registration, no open dynamic self-registration. Signed-in users configure their own private public clients with authorization-code/PKCE. Unattended service-account identities use an Admin-provisioned client ID/secret. Legacy interactive registrations are unsupported. Workers may share credentials. Display secrets only at issuance; store hashes.
- System settings provide user and agent configuration. A signed-in user may register a private public client and explicitly select boards and Reader/Contributor ceilings no greater than their own current access. Default to Reader. Generate a unique public client ID and a readable configuration name; show the selected permissions before confirmation. Exclude dynamic client registration (DCR).
- Old/new secrets can overlap during rotation. Revoke one secret and its issued token lineage, leaving replacement-secret tokens valid. Disabling identity revokes all access; never transfer claims implicitly.
- For a private agent, the owner's explicit configuration is the authorization decision. After the owner signs in, issue a grant automatically, limited to the configured boards and roles, requested scopes, agent grants and the owner's current permissions. Other users cannot authorize that private agent. Legacy interactive registrations and connections are unsupported. Changing configured access revokes the agent's existing connections and pending authorizations; a new authorization is required. An unchanged selection does not revoke connections. Reductions in the owner's own permissions apply immediately. Direct human Admin authority never automatically expands agent access.
- Refresh **30-day inactivity** expiry, configurable, no absolute expiry initially; rotate on use. Separate family per client connection and serialized refreshes. Exact reuse recovery remains a release gate, not an unlimited deferral of protocol security.
- Human sessions use secure HttpOnly cookies and CSRF protection. Preserve trusted actor/credential type server-side; a delegated agent does not become a human by supplying a flag or Admin scope. Confirmed interface boundary: MCP is bot-only; humans use the web UX through the HTTP API. Human-only operations are not exposed as MCP tools and require authenticated human context on the API; no human-confirmation bridge or MCP action link is required.

[OAuth contract](oauth-contract.md) owns protocol endpoint/flow detail and verified framework gaps. Native client and hosted M365 compatibility must be tested rather than inferred from a generic OAuth feature list.

## 5. Touchscreen and interaction

**R5.1 — Display.** Optimize a small, wide **1920 × 720** touchscreen in Chrome/Edge, OS-independent. Physical size/scaling remain validation inputs, not backend implementation blockers. Pixels are not assumed to equal CSS pixels.

**R5.2 — Touch/accessibility.** Essential flows cannot require hover/right click/long press/drag. Provide visible touch movement/ranking actions; drag is an alternative. Proposed targets: at least 44 × 44 CSS pixels, readable text, keyboard navigation/focus, accessible names and textual status. Compact header, persistent column headings and independent vertical column scrolling; overflow columns get visible horizontal navigation. Details accommodate limited height/on-screen keyboard with reachable actions and preserved inputs. Confirm destructive actions. Show actual ownership separately from routing hints. Provide narrow-layout fallback; scrolling must not trigger moves.

**R5.3 — Freshness.** Poll every **5 seconds** by default, configurable, with manual refresh. Preserve forms/edits/selection/scroll and do not overwrite draft data. Save conflicts use relevant revisions. Report stale/failure state. No push requirement initially.

**R5.4 — Loading.** Top **50 visible cards per column** initially, then Load more, with equivalent paginated API/MCP. Claim-next still searches all eligible work. Counts respect access/hiding/deletion; partial browser pages cannot redefine actual order. Concurrent reranking requires cursor/order reconciliation without silent loss/duplicates.

**R5.4a — Opt-in move sound prototype.** Owner refinement (2026-12-29): any committed task move between states, including agent moves, advances one note in a repeating phrase from a verified public-domain 1897 Dukas score. Sound defaults off each page load; explicit enablement, mute, volume and preview are available. Initial, hidden, offline and reconnection baselines are quiet; rapid bursts are bounded. This does not add general notifications. See [source, behavior and limitations](move-sounds.md).

**R5.5 — Search.** Board-scoped case-insensitive title/description text search, tag/column filters, paginated across all matching cards. AND between filter categories, column-display order then priority order. User refinement (2026-12-17): one 300 ms debounced search/filter box supports `tag:`, `state:` and `assignedto:` with double-quoted values containing spaces. `state:` names a column; `assignedto:` matches actual live claim worker/principal identity rather than routing tags. Unknown prefixes are literal text. Plain text matches title, description, routing tags and state names by case-insensitive literal substring. No general query language or cross-board search. Hidden Done excluded unless requested; deleted view separate. Proposed details: literal substring text, match-any within selected tags/columns, empty category imposes no restriction. Search changes neither claims nor inactivity timestamps.

**R5.6 — Disconnects.** No offline writes/queue. Preserve draft edits, show disconnected/stale reads, and resubmit mutations only on request with correct original/new operation IDs. Background reads may reconnect without losing edits. Cached state is never proof of current ownership.

## 6. Architecture, configuration, and operations

**R6.1 — Stack.** C#/ASP.NET Core, React/TypeScript/Vite. Serve built assets and API from one origin/deployment, with server-side human authentication. API and MCP call shared authorization/validation/transactional services; adapters do not duplicate business rules.

**R6.2 — Durable records.** Persist cards/tags/order, identity/grants/labels, sessions, claims, revisions, retry results and required audit/history. Every application state-changing transaction receives a change label shared by its event entries; snapshots record their last included watermark. Indefinite journal preservation is not a requirement for event-sourced state reconstruction.

**R6.4 — Minimal configuration.** Good defaults, small deployment-specific setup, optional advanced documentation. No need to repeat defaults. Global behavior defaults with board overrides, reset-to-inherit and effective-value/source reporting. Human Contributors/Admins edit board overrides; only human Admins edit global defaults. Security/owner/secrets remain deployment-scoped. Explicit disabled values are not absent. Routine precedence/bounds are documented implementation choices.

**R6.12 — Storage providers.** SQLite first on durable local-compatible storage, behind a replaceable transactional provider. Keep SQL/locking/migrations/order storage inside that boundary and policy in shared services. Providers must preserve complete atomic operations and pass common race/replay/revision/snapshot tests. No eventual-consistency substitute that weakens the contract. Snapshot destination providers are a separate interface.

**R6.11 — Capacity.** Start with tens of concurrent workers and thousands of cards, one application instance. Multiple replicas deferred. Select fixtures/latency/contention thresholds during implementation; bound list/history queries and snapshot staging.

**R6.5 — Workspace.** Documentation in `docs/`, source in `src/`. Avoid overwriting unrelated work.

Detailed agreed operational requirements are in [operations.md](operations.md):

| Area | Agreed direction |
| --- | --- |
| R6.3 / R6.6 | Durable mounts for local/cloud; database sidecars and required keys survive container replacement |
| R6.7 | Whole-installation consistent sanitized snapshots; client files and Azure Blob first through stream providers; journal labels; restore clears claims/sessions and replaces data |
| R6.8 / R6.9 | Localhost HTTPS first, Google sign-in required; internet/ACME later; direct Kestrel, no required reverse proxy |
| R6.10 | One-command Compose after setup; WSL2 equivalent; minimal validated configuration |
| R6.13 | Resolve latest supported .NET LTS at build, coherent SDK/target/runtime, record resolved versions/digests |
| R6.14 | Verified pre-migration snapshot; failed backup/migration blocks upgrade readiness, not an already-running board on ordinary backup failure |
| R6.15 | Versioned OpenAPI and explicit MCP tool contracts; validate the current pre-release contract. Compatibility baselines and migration guarantees start when the owner announces v1-complete; thereafter additive changes only within a version |
| R6.16 | Startup, liveness, readiness, Admin wellness and configurable OTel traces/metrics/logs via OTLP; collector optional; no sensitive payloads |
| R6.17 | Phase 8 orchestrated deployment on Kubernetes and Azure Container Apps (ACA), with safe instance replacement, ingress, health probes and verified durable storage |

[Container disk layout](container-disk-layout.md) separately specifies application data, key, certificate, ACME, secret and scratch boundaries. No public infrastructure or certificate automation has been provisioned.

## 7. Acceptance and delivery gates

| Test group | Required evidence |
| --- | --- |
| Data/provider | Cross-interface consistency, restart persistence, migration/rollback boundaries, shared provider conformance |
| Claims | Concurrent matching/fallback selection, one claim per worker across boards, expiry/renewal, stale-owner rejection, finish/release/recovery races |
| Revisions | Race two state-changing writes with the same expected revision: exactly one succeeds, the other conflicts. Missing versions fail. Stale Admin/override paths cannot bypass checks. Metadata/heartbeats do not invalidate finish; genuine stale content/order does. Verify atomic rollback, returned tokens, domain separation and restore-generation invalidation for every provider. |
| Retry/session | Lost responses, duplicate inputs/changed-input conflict, retained no-work, expired IDs, ended/reused names, reconnect/token rotation, handle redaction |
| Access | Board default-deny, invitation atomicity, grant/secret revocation, consent narrowing/expansion, human-only controls and no agent escalation; Phase 5B adds trusted-identity access requests, atomic Admin decisions, private-target handling and stale-approval denial |
| Cards | Ranked arrival, anchor conflicts, protected edits, immutable history, soft delete/restore, claimed-column removal rejection |
| Touch/query | Target display and keyboard, on-screen keyboard, paginated/search completeness, draft preservation, disconnects, Done hiding |
| Snapshot | Consistent export during writes, complete sanitized history, rejected invalid/newer formats, replace-only activation, new restore generation, no revived credentials/claims |
| Operations | Daily backup/28-day trim/newest retention, failure warnings/no unsafe trim, mounts/WSL2/certificates, LTS builds, readiness and telemetry failure isolation |
| Integrations | Codex CLI first; then desktop and GitHub clients; M365 only at public-hosting stage, with documented unsupported combinations |

Proceed to local implementation design and scaffolding using these decisions. Before enabling affected OAuth/mutation flows, close the remaining gates in [implementation-readiness.md](implementation-readiness.md). OAuth/OpenID standards checks and live client proofs remain required. No product decision here authorizes silently weakening authentication or adding an identity service.
