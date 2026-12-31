# Board entry and access requests

Status: **AR-01 implemented; AR-02–AR-09 planned**. AR-01 evidence is deterministic host/browser coverage; real Google and physical display verification remain separate. Owner direction recorded 2026-12-29: board links should offer sign-in when signed out and an in-app access-request/approval workflow when signed in without access. Home should offer sign-in when signed out. This is Phase 5B; [existing Phase 5 acceptance](phase-5-acceptance.md) continues independently. The implementation defaults below are proposed engineering choices, not evidence of delivered behavior.

## Entry behavior

| Location and current session | Intended page and action |
| --- | --- |
| Home `/`, signed out | **Sign in with Google**, returning to `/`. No access request without a target board. |
| Board `/boards/{id}`, signed out or session expired | **Sign in to open this board**. Preserve the canonical relative board URL through Google sign-in; never submit an access request automatically after returning. |
| Home, signed in | Show authorized boards, or the existing no-shared-boards state. No board-targeted request action on home. |
| Board, signed in with current access | Open the board normally. Reader/Contributor/Admin behavior is unchanged. |
| Board, signed in without access, including unavailable or unknown board IDs | **Board access needed** with **Request access** and a route back to authorized boards. Do not expose the board name, members, administrator contact details, cards or existence merely because the URL is known. |
| Board, signed in with a pending request | Show **Request pending**, its expiry and **Cancel request**. Offer an explicit status refresh; do not enqueue or resubmit requests in the background. |
| Board, request approved or access granted by another path | Reread current authorization before opening. A historical approval is not proof of present access. |
| Board, request declined, canceled or expired | Show the request's outcome and any permitted next action. A fresh request is explicit and subject to cooldown/limits. |
| Session/board lookup fails with a connection error or 5xx | Show a retryable loading failure, not a claim that the user is signed out or needs access. |

These are page states, not a change making all errors HTTP 401. Public HTML shells remain separate from protected JSON responses. API 401 means no valid session; existing inaccessible/missing-board queries retain their non-disclosing 404 behavior. A signed-in access-needed page must not repeatedly prompt sign-in. A 401 during a request/status/review operation returns to the sign-in path with the board destination retained.

## Requester journey

1. Follow a board link and complete Google sign-in if needed.
2. If current access is absent, choose **Request access**. Show the signed-in account and target link so the user can check both; do not reveal private board metadata.
3. Submit an optional plain-text reason. The service derives the applicant's stable Google principal from the authenticated session. Verified email/display labels, when available, come from validated identity claims and are review metadata, never authority supplied in the request body.
4. Receive a receipt and pending state. A request grants no board access, agent access or temporary role. The applicant can inspect/cancel only their own request.
5. After an Admin decision, explicitly refresh status or revisit the board. Open it only if a fresh permission read succeeds.

Proposed defaults: request Reader access; optional reason at most 1,000 characters; seven-day pending expiry; one pending request per applicant/board; at most ten pending requests per applicant and five new requests per hour. Repeated submissions while pending return the same request without extending its deadline. Exact operation retries neither create another request nor duplicate decisions. Declines have a proposed 24-hour re-request cooldown. Bounds and cooldowns should be configurable and tested using transaction time. Requests and their status are private; no email, push notification or external messaging service is required.

Syntactically valid missing and inaccessible board IDs must receive the same initial receipt/status treatment. An initial receipt acknowledges the request, not that the board exists or that an administrator will respond. Missing-target requests may expire without a decision; only valid existing boards appear in an Admin's board-scoped queue. Malformed IDs can be rejected uniformly. Keep reasons and account labels out of operational logs, metrics and ordinary card history.

## Administrator journey

Add **System settings → Users → Access requests**, scoped to the current Board selector and using the compact icon/optional-label conventions. Keep it distinct from **Invites** and **Pending Responses**, which concern invitations issued by an Admin.

The queue shows the authorized board name, applicant's stable identity and verified display information, submission/expiry, reason and request revision. It uses cursor pages of 50. Opening a row offers **Approve** and **Decline** with textual confirmation of the applicant and board. Reader is the approval default; Contributor requires an explicit Admin choice. An optional decision note is visible only to the applicant and Admin. Reviewing the queue or a request never grants access.

Approval checks current Admin authority, active applicant, board, pending/unexpired request and expected request/membership state in one transaction. It creates the explicit human board grant, records the decision/audit and saves the retry result atomically. It never grants installation Admin or enrolls an agent. Decline records only a decision, not a permission change. Competing approve/decline/cancel operations have one winning revision. An unchanged retry returns its original receipt without reapplying a grant.

If membership arrives through an invitation or another administrative path, resolve the outstanding request as satisfied without changing that role. If membership is subsequently removed, an old request/approval cannot restore it. Membership removal cancels older pending requests for that applicant/board; any later request must be new and reviewed anew. Account disable and installation-generation changes invalidate pending authority. A request remains historical after its decision; current account/grant checks still control access.

## Application, storage and API work

Use the existing trusted human actor, transactional storage boundary, CSRF protection, operation contexts/nonces, named administration revisions and retry handling. Approval and membership invalidation belong in shared application policy, not React or HTTP adapter logic. Agents cannot submit, review or decide requests; no MCP tools are added.

The storage task must settle preservation of the current schema-6 demo before implementation is promoted. A schema-6-compatible private audit-backed projection, following the existing invitation approach, is the first option to assess. Prove bounded pages, query cost as audit volume grows, uniqueness, restart persistence and races. If an indexed durable schema change is needed instead, explicitly revise the deployment dependency around Phase 6 upgrade safeguards. Do not introduce a silent migration, reset existing data, or make the UI depend on unimplemented upgrade safety. Isolated fresh fixtures can prove the feature without replacing the owner's data.

Proposed human HTTP surface below is a design sketch, **not registered routes or additions to the live OpenAPI file**:

| Method and proposed route | Purpose and authority |
| --- | --- |
| `GET /api/v2/boards/{id}/access-request` | Active human's own latest request/status, or null; does not reveal whether the board exists. |
| `POST /api/v2/access-requests` | Submit the target board ID and optional reason; bind applicant server-side. Require CSRF and operation envelope. |
| `POST /api/v2/access-requests/{id}/cancel` | Applicant cancels their pending request with its current revision/validator. |
| `GET /api/v2/admin/boards/{id}/access-requests` | Direct human Admin's bounded review queue; no ordinary member or bot access. |
| `POST /api/v2/admin/access-requests/{id}/decide` | Direct human Admin approves/declines with explicit approval role where applicable, current revision/validator and operation envelope. |

Use existing distinguishable command outcomes and revision/replay semantics. Do not change issuer, OAuth scope or callback rules for this workflow. Publish actual request/result/error schemas alongside route implementation, then extend the shared `human-contract` proof; do not advertise unimplemented endpoints in the current implemented-operation manifest. Before v1-complete, only current implemented contracts are validation targets.

## Implementation tasks

AR-01 is implemented; the remaining tasks are **planned/unstarted**. The IDs form the repository task breakdown; they are not claims that live board cards or endpoints were created.

| ID | Phase | Deliverable | Dependencies and acceptance |
| --- | --- | --- | --- |
| AR-01 | 5B | **Implemented** — separate home/board entry, authentication, access-needed and retryable service-failure states; canonical board return URL and no setup/sign-in dead ends. | Exercise applicable entry-matrix rows, including a linked board beyond the first picker page and 401 after expiry; request states are AR-05. |
| AR-02 | 5B | Settle the schema-6 preservation approach and implement private durable request lifecycle, projection, expiry, duplicate suppression, limits and cursors. | Resolve the storage/deployment checkpoint above; prove real-SQLite restart, races, bounded query behavior and generation separation. |
| AR-03 | 5B | Implement applicant submit/read/cancel application operations and HTTP adapters. | AR-02; trusted identity, CSRF/envelopes, exact retry, cancellation, limits and non-disclosing unknown/private-target treatment. |
| AR-04 | 5B | Implement Admin review/approve/decline and integrate membership/account invalidation. | AR-02; one transactional request decision/grant/audit/result; no stale grant revival, implicit elevation or bot authority. |
| AR-05 | 5B | Build the board-entry request form, receipt, pending/outcome states, cancellation and explicit refresh. | AR-01, AR-03; keyboard/touch, offline draft preservation without automatic writes, account/target clarity and no private metadata leaks. |
| AR-06 | 5B | Add the scoped Admin **Access requests** view with explicit role choice and confirmations. | AR-04; use the existing current-board default, optional labels, 44-pixel targets and stale-state reconciliation. |
| AR-07 | 5B | Publish implemented OpenAPI and complete shared-registry, browser and target-runtime proofs. | AR-03–AR-06; include malformed/unknown/private targets, identity spoofing, own-request isolation, bots, CSRF, duplicate/lost responses, expiry, conflicting decisions, existing membership and membership removal races. |
| AR-08 | 5B | Complete real Google and Chrome/Edge acceptance and record evidence. | AR-07; two accounts request/approve/deny/cancel; current Reader/Contributor behavior; no implicit access; target touchscreen, focus and OS keyboard. |
| AR-09 | 6 | Integrate request state with sanitized snapshots, restore-generation invalidation and the chosen safe upgrade strategy. | Keep pending security workflow state/replay contexts out of portable exports; retained decision history must not revive requests or grants on restore. No Phase 6 implementation is pulled into this planning change. |

AR-02 storage design can proceed independently of AR-01. AR-03–AR-06 follow their listed dependencies; AR-07 and AR-08 close the new Phase 5B gate. AR-09 is tracked with Phase 6. If AR-02 identifies a required schema upgrade, record that explicit dependency before promising deployment to the existing demo.

## Completion evidence

AR-01 verification on 2026-12-30 used a dirty tree: `bash src/Build/test.sh backend human-auth`, `bash src/Build/test.sh web` and all 16 production-bundle Chromium browser scenarios passed. The auth proof covers setup/invitation continuations; browser proofs cover draft preservation through failed polling and missing columns. The strengthened entry and polling browser suites passed again (9 scenarios). `bash src/Build/verify.sh` passed with temporary and publish outputs redirected into the project work area. These fixtures do not verify real Google sign-in, branded Chrome/Edge or a physical touchscreen. Request-state matrix rows remain AR-05.

The new live check is L7 in the Phase 5 acceptance checklist. It is **not runnable yet**. Show signed-out home and board sign-in, preserved board destination, signed-in request submission without board visibility, pending/cancel/decline/expiry, Admin Reader approval and explicit Contributor approval, and fresh access after approval. Verify that removing membership or disabling the account defeats old approvals/retries. Record both accounts' observations without credentials, invitation links, request reasons or personal identifiers in public evidence. Existing L1–L6 remain open on their own merits.
