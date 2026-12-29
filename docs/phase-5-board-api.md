# Phase 5 — Board API and touch UI

Planned addition (2026-12-29): [Phase 5B board entry and in-app access requests](board-access-requests.md) adds separate sign-in/access-needed states and a human-Admin approval queue. Its proposed routes and task breakdown are design only; the current HTTP/MCP manifests and implementation have not changed. The existing live invitation walkthrough can continue independently.

**Version transition:** The notes below are historical evidence for HTTP v1 and MCP v2. Current board roles cover every state and use [human HTTP v2](contracts/human-v2.openapi.json) and [MCP v3](contracts/v3/mcp.json); see [agent setup](copilot-agent-setup.md) for client migration. Old state-access controls and restrictions described below are superseded.

The current [human HTTP OpenAPI draft](contracts/human-v2.openapi.json) describes browser sessions, board and card operations, administration, agent provisioning and owner-scoped agent listings. The active [worker MCP contract](contracts/v3/mcp.json) is separate. Historical drafts are references only; compatibility guarantees begin after the owner's v1-complete announcement. Historical implementation notes below describe retired board-scoped and legacy-agent workflows; they are evidence, not current setup instructions. System settings exposes My agents to signed-in users and Users only to installation Admins. Legacy interactive enrollment, consent, board client listings and connections are unsupported. Admin APIs and client credentials for confidential service accounts remain available.

On 2026-12-27, host verification with existing dependencies passed the full backend registry, web tests and production build, publish, suite-runner checks, contract checks and the human OpenAPI runtime proof. Focused Chromium agent and Users tests passed. `oauth-legacy-retirement` additionally verifies that existing legacy codes, refresh credentials and delegated bearer tokens fail, while confidential client credentials remain usable. This is host-only evidence; the running demo was not rebuilt and no live authentication was repeated.

`python3 src/Build/test-apple-containers.py` also passed the full Linux ARM64 proof registry and hardened HTTP smoke/restart checks on Apple Containers 1.2.0, using the pinned stack. The dirty-worktree test image digest was `sha256:8d3cfad75c24952386c155b293bdf25abf64c528a819d4105c8ee54484636574`. The runtime reported UID/GID 1654, zero effective capabilities, NoNewPrivs 0 and Seccomp 0. This does not establish live authenticated client or durable-volume recovery behavior.

After review, host full verification and the focused Chromium agent-setup proof passed with existing dependencies on the dirty worktree. Apple Containers 1.2.0 also passed the Linux ARM64 registry, runtime isolation and restart checks on image `sha256:d04da3c5d5e61ef816a4bdc626e7fbe94e0d29565cc94d0841a2ad45991b948e`; UID/GID was 1654, effective capabilities zero, NoNewPrivs 0 and Seccomp 0. This image was not deployed and these checks do not establish live authentication or durable-volume recovery.

Behavior settings use `GET /api/v1/admin/behavior`, `GET /api/v1/boards/{id}/behavior` and revision-checked `POST /api/v1/behavior`. System settings exposes global defaults to human Admins; Board setup exposes overrides to authorized readers and editing to human Contributors/Admins. Explicit disabled and inherit values are distinct; effective values and operator precedence are described in [board search](board-search.md). Fresh schema 6 is required; earlier databases are refused rather than silently migrated.

On the dirty worktree based on `cd33ae6`, full host checks passed with the existing locked dependencies (the `verify.sh` steps except `npm ci`), including all backend suites, web tests, contract/runtime checks and publish. Six sequential Chromium fixtures passed, including behavior save, exact retry and expired-result reconciliation at 360 px. `python3 src/Build/test-apple-containers.py` passed the Linux ARM64 registry and isolation/restart checks on Apple Containers 1.2.0 with image `sha256:084f826047b250237a1ba76bf2fae18ab362d2776ab17aae6ea86ee6d0d43d5c`; UID/GID was 1654, effective capabilities zero, NoNewPrivs 0 and Seccomp 0. These do not establish live multi-account, physical-touch or durable-volume recovery behavior.

Private agent owners can replace their selected boards and roles via `POST /api/v1/agents/access` or **System settings → My agents → Edit board access**. The revision-checked mutation enforces the owner's current permissions and preserves exact retries. A changed selection revokes existing connections and pending authorizations, so the client must sign in again; an unchanged selection leaves them intact. Board setup uses a board-and-pencil icon, while System settings retains the gear.

Use the browser session cookie for reads. For writes, also send the CSRF cookie and matching request header. Treat revisions as opaque objects and retain the exact operation body and any conditional headers for an uncertain retry. The [README examples](../README.md#http-api-examples) illustrate the flow. The [current acceptance checklist](phase-5-acceptance.md) supersedes historical pending-work notes below; Phase 5 remains open for its live-account, client and physical-display gates.

The draft passed OpenAPI 3.1 structural validation with `openapi-spec-validator 0.7.2`. Run `python3 src/Build/check-contracts.py` to check local references, session and CSRF requirements and revision preconditions. These checks do not establish full runtime conformance.

In progress after the reviewed Phase 4 checkpoint `fae9a50`. Phase 4 production refresh was enabled only after the completed proof and explicit operator approval.

The first query slice moves human board reads into `BoardQueryEndpoints`, retaining the shared application authorization and cursor rules. Google browser sessions authenticate these APIs; agent bearer credentials remain restricted to MCP.

| Route | Behavior |
| --- | --- |
| `GET /api/v1/boards?limit=50&cursor=…` | Currently visible boards and continuation; maximum 200 |
| `GET /api/v1/boards/{id}/columns` | Currently permitted columns; 404 when none are visible |
| `GET /api/v1/columns/{id}` | Permitted column or 404 |
| `GET /api/v1/columns/{id}/cards?limit=50&cursor=…` | Bounded priority page; maximum 200; continuation and order revision |
| `GET /api/v1/cards/{id}` | Permitted live card or 404 |

Invalid page inputs return 400, stale traversal returns 409, and missing/private column pages return 404. Page outcomes use snake_case consistently. Reads do not mutate card inactivity or claims. Tests use authenticated HTTP to verify two-page advancement without duplicates, invalid inputs, column discovery and private-resource concealment.

Remaining Phase 5 work includes complete query/OpenAPI contracts with opaque revisions, search/filter/inactivity behavior, structural and administration commands, the touch UI, polling/draft handling, and the documented browser/accessibility acceptance evidence. This slice is not Phase 5 completion.

Verification: full host verification and Apple Containers passed, including seven new authenticated HTTP checks (71 human-auth/query checks total) and all 112 Phase 4 checks. Linux image: `sha256:9ac5de1ed052fdbd8ab2e09691b0d60dbdc565baec1f7e86ebe50a5cc9c61958`. Runtime checks retained UID 1654, zero capabilities, read-only root, resource limits and restart behavior. Standards/security and specification reviews found no blocking issues in this slice. Apple runtime NoNewPrivs/seccomp limitations remain unchanged.

## Initial authenticated board screen

The frontend now uses the real Google session and human API: board picker with further board pages, Ready/intermediate/Done columns, initial 50-card pages with Load more, card details, create and content edit. Controls have visible labels, keyboard focus indicators and 44-pixel minimum targets. React renders card text without HTML interpretation.

Five-second visible-tab polling updates loaded card pages while keeping the editor draft separate. A stale edit retains the draft and offers an explicit current-card reload. Offline saves fail immediately and are not queued. An interrupted mutation retains its exact request body/context/nonce in memory for an unchanged retry; changed requests cannot silently replace an unknown-result save. This state is intentionally not persisted or auto-submitted after reconnect.

Real-browser evidence on the isolated Google-authenticated proof installation: board and columns rendered; created a Ready card; typed a description; manually refreshed without losing the draft; saved and saw the updated card content. The first browser pass exposed an old running host without the new query route; restarting that isolated host fixed it. Subsequent UI changes put Done last, match the server's 200-character title bound and refresh previously loaded pages during polling. Follow-up review found and corrected in-flight draft overwrites, poll/page races and retry-reconciliation dead ends. Inputs are disabled during saves; slow polls do not supersede each other; loaded-page counts survive manual refresh. An explicit original-save retry sends the frozen request independently of newer draft text; expired retries require a fresh read and explicit reconciliation, on the original board.

The complete touch acceptance matrix, conflict/lost-response browser fault injection, narrow-screen/on-screen-keyboard checks, complete ownership presentation and drag alternatives, search/filter/inactivity, administration and opaque HTTP revision contracts remain pending. This screen is an implementation slice, not completion of Phase 5.

Reviewed screen verification: TypeScript/Vite production build passed; host verification passed 71 human-auth/query checks and 112 Phase 4 checks alongside prior domain/SQLite/worker proofs. The final Apple Containers build passed the same proofs plus effective UID/capability/read-only/resource-limit/HTTP/restart checks. Final screen image: `sha256:9b0f04349e0146ea2aa599586191304571f1643769ac423e6a8c5d415892a9a7`. Both standards/security and specification follow-up reviews cleared all reported findings. The narrow-screen and browser fault-injection limitations above remain explicit.

## Ownership and touch controls

The human-only card activity query checks card access and live claim ownership in one transaction, returning worker display name, registered principal label and expiry without exposing session handles. Private or deleted cards remain 404. The details pane polls that status independently from editable drafts and shows routing tags separately.

Visible forms now edit tags, move an unclaimed card to a selected column, and move priority up/down using a visible stable card anchor and the loaded page order revision. Tag/rank responses update metadata without silently advancing the content revision of an existing content draft. Movement requires the draft to be reconciled first, and current source/destination order and content revisions remain server-enforced. No human override or agent authority is synthesized.

Real-browser checks on the normal Google-authenticated host saved routing tags, moved the unclaimed browser proof card from Ready to Doing and reordered two Done cards with the priority button. The ownership query has HTTP tests for a real live Quality-1 claim and private-card concealment. Remaining Phase 5 work includes full administration, opaque HTTP/OpenAPI contracts and the complete touch/fault-injection acceptance matrix.

Follow-up UI review fixed comma-containing tag round trips by using one tag per line, and prevented independent content saves/moves from advancing an intentional tag draft past its original metadata revision. Browser validation saved and resaved the single tag `UI,UX` without splitting it. Both review axes cleared the fixes.

Ownership/touch slice verification: frontend production build, full host checks and Apple Containers passed (71 human-auth/query checks and 163 refresh/MCP checks, plus prior proofs). Both review axes cleared the changes. Image: `sha256:64cec0b9f3c73cf4f596301d9fa21c0c4bdb4c9701adfc2fc2a76ed41362e7f8`. Effective runtime checks and the documented Apple NoNewPrivs/seccomp limitations are unchanged. The remaining Phase 5 work listed above is not claimed complete.

## Unified search and inactivity filtering

[Search grammar and evidence](board-search.md) records the user-selected debounced box with tag:, state: and assignedto: prefixes, shared HTTP/MCP queries and complete authorized paging. Fresh Done cards remain visible; only Done cards beyond the configured inactivity window are hidden by default. Column pages expose an inactive count and explicit include-hidden control. Time-based hiding is read-only, and cursor deadlines require reconciliation when visibility changes. Global/per-board private operator defaults are supported; public settings administration remains pending.

Search/demo checkpoint verification: full local build/proofs, contract checks, frontend production build and publish passed. The pinned Linux build passed 71 human-auth/query, 171 OAuth/MCP, 39 search and 15 Administrator-principal checks alongside previous storage/domain proofs. Four build-context tests passed. Apple demo HTTPS/isolation checks and restart passed; a real Google-authenticated browser retained its board and session across image recreation. The separate actual-ext4 SQLite acceptance proof passed. See [local demo](local-demo.md). Phase 5 administration, full HTTP/OpenAPI revision contracts and the complete touch/fault matrix remain pending.

## Board setup state controls

The setup cog opens a modal with a side menu on wider screens and a wrapping row of buttons on narrow screens. General contains board naming, device preferences and the board link. States contains the workflow editor. AI Agents contains the MCP URL and, for authorized administrators, registration controls. Switching sections keeps unsaved names. Opening setup from New card preserves the draft and destination. The former link led to installation bootstrap and its success page had no path back. That bootstrap page now includes an Open board link.

Human Contributors and installation Administrators can add freely named intermediate states and rename existing intermediate states. Ready and Done retain their protected roles. Names are bounded to 200 characters, normalized, nonblank and unique within the board without case distinctions; boards support at most 200 states. Tags remain independent. State identity, card revisions and claims survive renames.

Human-authenticated endpoints: `GET /api/v1/boards/{id}/states`, `POST /api/v1/states`, `POST /api/v1/states/rename`. Writes require CSRF, the existing operation envelope/nonce, and expected board administration revision for creation or state administration revision for rename. Atomic writes advance the relevant administration revisions and append history. Readers and agents cannot organize states. Existing selected access lists are not broadened. The following update adds removal and batch creation.

Browser regression procedure: open New card, enter an unsaved title, open Board setup, choose States, type a new state, save it, rename that state, and check the unsaved title and destination remain. Refresh while setup is open and verify exactly one setup panel remains with its input intact. The first browser run found colliding sibling React keys for setup/search; these now use distinct prefixes.

Verified state-setup checkpoint: full local verification passed with 76 human-auth/query checks, 171 OAuth/MCP checks, 39 search checks, 15 administrator-principal checks and 12 state checks, plus prior domain/storage proofs. Final Linux build passed the same suite. The repository Apple runtime runner passed frontend/HTTP, non-root/read-only/capability/resource-limit and stop/start checks; the HTTPS demo checks passed after recreation. Final demo manifest: `sha256:0d690e04c30c9f97ce4e99076e95ed720854484b587e837adada8ca9ee6ed179`.

Real Google browser verification on the demo: opened New card, typed an unsaved title, opened Board setup, created “Waiting for review,” renamed it to “Review,” and refreshed. The board/state selector reflected both writes; the title remained unchanged and exactly one setup panel remained. The disposable card draft was canceled without creating a card; Review remains in the demo. A local runtime interruption required restarting Apple Containers and signing in again; no auth boundary was bypassed.

## Multiple intermediate states

In **Board setup → States**, enter `Design, In progress, Review` and choose **Add states**. The board appends three intermediate columns in input order before Done. Each comma separates names. Rename accepts a literal comma. Blank names, duplicates ignoring case, or exceeding 200 total states reject the entire batch. Existing intermediate states display in creation order instead of random ID order.

Choose **Remove** beside an intermediate state, select another state on the board and confirm. The destination is required even for an empty state. Live cards append after existing cards in priority order. Active claims block removal. A changed board or source/destination order requires reloading states. Ready and Done remain fixed. The editor keeps a new card draft open and clears an invalidated destination so the user can choose again.

The human endpoints `POST /api/v1/states/add` and `POST /api/v1/states/remove` use the existing CSRF and operation replay checks. The UI converts comma-separated input to a names array. List changes require board-wide Contributor or Administrator access. Renaming uses individual state permission. Removal cleans selected grants without broadening them and records card moves in the same transaction. Deleted rows remain deleted and their foreign key follows the destination. Existing history is immutable. Manual reordering remains pending.

Verified with `bash src/Build/verify.sh`, `python3 src/Build/test-apple-containers.py` and `python3 src/Build/demo.py up --recreate`. Host and Linux passed 18 state checks including batch order, atomic rejection, stale removal, replay, card migration and live claim protection. Apple restart and HTTPS demo readiness passed with the recorded stack. Demo manifest `sha256:8d1ad1c0c76f9e43a30c2d32c4946afae6cb88b472a79fb9da407da7da8a0b05`. An authenticated browser initially displayed the old single-state editor. After refresh, renaming the combined column to Design and submitting Development, Testing, Review created three separate additional columns. All four survived recreation and reload. The HTML now returns Cache-Control no-store, verified over HTTPS. The updated demo image is `sha256:a1e97ccdfc63c7d31b1a7d5e6102f85364e5a169e6e52488609edef0bb52c324`. Removal was tested in the automated suite only.

### New card verification

Create saves the title, state, description and optional routing tags in one transaction. Enter one tag per line so commas remain valid within a tag. Opening the saved card previously checked the pre-save draft and prompted for discard. Successful creation now skips that check while protecting unrelated edits.

With the recorded stack in `src/Build/stack.json`, `bash src/Build/verify.sh` and `python3 src/Build/test-apple-containers.py` passed. HTTP coverage includes reading back the description and normalized tags and rejecting invalid tags. After `python3 src/Build/demo.py up --recreate` (manifest `sha256:bfb95c99f2452140c621e8cd0aaaed34a76c5e06e9fac324681d1def19c0b16e`), a signed-in browser confirmed one click opened the created card with its description and both tags and no discard prompt.

Review follow-up verified with `bash src/Build/verify.sh`. Single and batch creation share the board-wide permission check. Removal records the former ID in immutable `card.deleted_state_removed` history before updating a deleted row's foreign key. Restore must require an explicit destination if this event occurred since deletion, even when the replacement foreign key still exists. Restore UI and command remain pending. SQLite tests cover restricted creation, deleted references and grant revision with three empty selected allowlists.

### Concurrent state removal and claim acquisition

`PhaseTwoProof.StateRemovalRace` starts a real worker claim and a human removal together on independent SQLite connections. A claim win leaves both cards in place and preserves the selected grant. A removal win appends both cards in order, leaves no live claim and leaves an empty selected grant. The proof accepts either serialized outcome and checks the resulting rows. A single run does not guarantee both schedules occurred.

On top of `c4a94a8`, `bash src/Build/verify.sh` and `python3 src/Build/test-apple-containers.py` passed with the pinned stack in `src/Build/stack.json` (SDK 10.0.405, runtime 10.0.16) and Apple container 1.2.0. Both runs passed the race checks. Linux ARM64 manifest `sha256:fd45e9c45079da7a4c49a792b6e6433d5dc137b6154295a76636448b8cf9ce8e` passed the disposable HTTP and restart checks with UID 1654, zero capabilities and denied root filesystem writes. NoNewPrivs and Seccomp were both 0. The unconfigured HTTP smoke test correctly returned 503 for readiness.

The same runtime manifest passed the configured HTTPS demo checks after `python3 src/Build/demo.py up --recreate`, including loopback publication and authentication enforcement.

### Compact board navigation

The top rail contains the board picker, search, inactive Done toggle (eye), refresh, Deleted cards (when authorized) and Board setup (cog). Overflow adds column navigation arrows. The plus in Ready opens New card and focuses Title. If Ready is outside the visible grant, the first available column hosts the action. The details pane sits beside the board on wider displays.

Verified with `bash src/Build/verify.sh`, `python3 src/Build/test-apple-containers.py` and `python3 src/Build/demo.py up --recreate` on the recorded stack and Apple container 1.2.0. Initial disk exhaustion interrupted image import. Removing the disposable proof image reclaimed 80.76 GB. Rebuilding both affected runtime tags resolved the mount failure. Manifest `sha256:2cee8c94a8bf65dcd46d1b1a20ba121b27cdfb52ab71274dbc36808e5b4b22c3` passed restart, isolation and HTTPS demo checks.

Signed-in in-app browser checks at 1920 × 720 showed a 55 CSS pixel rail and all five demo columns. Ready plus focused Title and selected Ready. At 390 × 844 the rail wrapped search onto a second row and the cog opened setup alongside New card. No page overflow or visible buttons under 44 × 44 in those checks. Physical touch, on-screen keyboard and separate Chrome/Edge acceptance remain pending.

### Touch and keyboard refinements

The rail defaults to icons with accessible names. Board setup opens as a modal dialog. Its toolbar label preference is browser-local. The Ready control has a 40 px visible face inside a 56 × 56 CSS pixel button. It changes to a pencil while a draft is open. Disabled actions use native disabled state and a dashed border. Board notifications use a polite status region and float above the bottom edge. Tap the entire completed message to dismiss it. In-progress messages clear when work finishes. Recovery actions remain separate.

Host verification passed with `bash src/Build/verify.sh` before the final icon and preference adjustments. The final `python3 src/Build/demo.py up --recreate` and `python3 src/Build/test-apple-containers.py` passed with Apple container 1.2.0 and the recorded stack, runtime manifest `sha256:315610f44807eb989d541c90af68b463baf81bb15ff903a055cd4e3e67f4916f`. Signed-in browser checks covered Escape preserving a draft, focus return, optional labels surviving reload, selection and independent save enablement. At 390 × 844 and 1920 × 720 the Ready target measured 56 × 56 with no visible board buttons under 44 × 44. The refresh notification measured 52 px high with 12 px bottom clearance at phone width. Dismissal kept the board in place. Physical touch and assistive technology testing remain outstanding.

### Board names and creation

A human installation Admin can select **＋ New board…** in the board picker. This uses `POST /api/v1/boards` with a name and the normal operation context, nonce and CSRF header. It creates a private board with Ready, Doing and Done. The picker switches to the result unless a card draft needs to stay on the original board. The initial owner setup flow remains separate.

`GET /api/v1/boards` returns `canCreateBoard`. The board states query returns `canRenameBoard` and the board administration revision. Board setup is a modal. Enter a changed, nonblank board or state name to reveal a trailing checkmark, or press Enter. Board names have a 200-character limit. `POST /api/v1/boards/rename` takes `boardId`, `name`, `expectedAdministration` and the same mutation envelope. The transaction checks human Admin access and the current revision, updates only the name and board revision, and records `board.renamed`. A stale revision requires review. Neither the ID nor existing grants, cards or state IDs change.

The board Refresh button reloads board data. An open tab continues running the frontend it originally loaded until page navigation or reload. Save drafts before reloading after a demo update.

Verified with `bash src/Build/verify.sh`, `python3 src/Build/demo.py up --recreate` and `python3 src/Build/test-apple-containers.py` on the recorded stack and Apple container 1.2.0. Runtime manifest `sha256:d9187e4531d6f65a433824755978f3d641faece1a217269d61a45932666f3978`. HTTP and SQLite tests cover creation, rename, readback, CSRF, role denial, stale and missing revisions, invalid names and single-event replay. The signed-in browser opened and canceled New board, then verified Setup was modal and both checkmarks appeared on edit, aligned exactly with each input's right edge at 44 × 44, and disappeared on reverting. No persistent demo board changes were made.

### Card history

Open History from card details. The authenticated `GET /api/v1/cards/{id}/history` and read-only MCP v2 `card_history` tool share a transaction that checks current card access, including deleted-card restrictions. Pages return at most 50 entries ordered by descending immutable event ordinal. Pass the returned nextCursor for older entries. It binds the card, restore generation and exclusive ordinal. Timestamps are display values only. The dialog reloads on open and supports Load older. Admins can also open History from **Deleted cards**.

Host verification (`bash src/Build/verify.sh`) passed, including same-time events, concurrent appends, malformed, mismatched and previous-generation cursors, and deleted-history denial through Reader and Contributor HTTP and Contributor MCP. The official SDK's exported tool list matched the updated schema. A fixture marked a card deleted directly in disposable SQLite. This does not prove a delete or restore command. Apple container 1.2.0 with the recorded stack passed `python3 src/Build/demo.py up --recreate` and `python3 src/Build/test-apple-containers.py` (manifest `sha256:156c88d7a76057177a827457da4ce91574d2bdd892a7832e1c7f567779165fef`). A signed-in browser displayed the creation event and its date on an existing demo card.

### Filtered columns and card dialogs

The board now filters in place and both New card and Card details use modal dialogs. New card keeps a setup cog for editing states without losing the draft. Status messages use light green for success, blue for progress, amber for warnings and red for errors. Warnings and errors include words and distinct symbols.

Host `bash src/Build/verify.sh` passed. An isolated Playwright 1.58.2 Chromium check with synthetic responses verified three matching cards across five retained columns, clear restoring all 16 cards, both dialogs, and the rendered warning, success and server-error colors. The README screenshot uses the built frontend and only fictional data. The fixture did not exercise authentication. Apple container 1.2.0 with the pinned stack passed `python3 src/Build/demo.py up --recreate` and `python3 src/Build/test-apple-containers.py` including HTTPS demo readiness and the separate HTTP isolation and restart checks. Runtime manifest `sha256:57126d03dfa98f77f2b10fe856dc2658708087b76727bca46106bdcf65e36f2f`.

### MCP server URL in Board setup

The authorized states response includes `mcpServerUrl` from `OAuthRules.Resource`. Copying it grants no access. Agent authorization and board permissions still apply.

With SDK 10.0.405, Source Link rejected the repository’s 64-character Git revision. `EnableSourceControlManagerQueries=false bash src/Build/verify.sh` passed, including the endpoint assertion. Isolated Chromium with synthetic data and a simulated clipboard verified copying, manual selection on denial and 360 px layout. No new OAuth connection was made.

Apple container 1.2.0 passed `python3 src/Build/demo.py up --recreate` and `python3 src/Build/test-apple-containers.py` with the pinned stack. The demo manifest was `sha256:7adf8e96b4a0a8a11111eec2cf7c6d77f277e41811fed8208bacda4f98e8545d`.

### Connect AI Agent

[Current setup instructions](codex-cli-setup.md). Private agents are configured under System settings, not board setup. An unchanged retry retains the generated ID and operation envelope. Disabling a client affects all its boards.

[Experimental Copilot setup](copilot-agent-setup.md) also offers explicitly registered CLI and VS Code profiles with an operator-supplied callback. Their OAuth and processing interoperability are not verified.

- Host verification with `EnableSourceControlManagerQueries=false bash src/Build/verify.sh` passed the public Reader registration query. The final frontend built during demo recreation. Isolated Chromium at 360 px verified Reader defaults, configuration and login copy with a simulated clipboard, and the revocation UI. Codex parsed the sample TOML.
- Apple container 1.2.0 passed `python3 src/Build/demo.py up --recreate` and `python3 src/Build/test-apple-containers.py`. Runtime image manifest list `sha256:be37b8395a989368d076a3e8b3e3130d619a11684911a65787882741833cf876`. The smoke runtime reported NoNewPrivs and Seccomp both zero.
- On a separate named demo with fresh volumes, a Google-authenticated Admin created a test board and registered a Contributor from Board setup. Codex CLI 0.153.0 in a temporary home used the generated configuration and browser consent. Codex app-server tool calls read the contract, sole board and columns, started a worker, created and found a Ready card, and ended the session. The UI showed the card and recovered the registration after reopening. Revoking the client caused the next Codex handshake to report `Auth required`. Logged out, removed the disposable volumes and verified the regular demo was ready.
- This live run covered one Contributor board. It did not exercise live Reader write denial, a second ungranted board or Codex Desktop.

### Reader validation and review

With the same image and a fresh isolated demo, created two boards and registered a Reader through Board setup. Codex CLI 0.153.0 requested only `kanban.read`. Google-backed consent offered only Read on the selected board. Codex discovered just that board and its columns. A direct `cards_search` on the other board returned `permission_denied`. A named session obtained a valid operation context and `card_create` returned `permission_denied`. Searches before and after confirmed zero cards. The session ended successfully. Logged out, removed both temporary volumes and restored the regular demo with readiness verified.

After review, the host suite also checks Reader registration denial and registration-list privacy. An isolated 360 px Chromium fixture interrupted the first provisioning request, reloaded setup, retried with an identical request body and checked manual clipboard fallback. Live runs used the pre-review image. Desktop integration remains untested.

Post-review verification passed with `EnableSourceControlManagerQueries=false bash src/Build/verify.sh` and `python3 src/Build/test-apple-containers.py` on Apple container 1.2.0. Runtime manifest list `sha256:43aaacb7e0ee7e3d8b0fb59c7288056b109894589f98bbc4d82f9a55f82340ed`.

### Board links and QR codes (R1.7)

Board setup offers the canonical URL and a locally generated QR code. The public shell at `/boards/{boardId}` contains no board data. The picker updates the address using the stable ID. A direct visit checks board access even when the board is outside the first picker page. An inaccessible link leaves the picker unselected. Sign-in carries only the local board path. A localhost QR code is useful only on the machine serving the demo.

- SDK 10.0.405 host tests cover canonical origin, unchanged links after rename and the OIDC return destination using the test backchannel. `qrcode.react` 4.2.0 is pinned. npm audit reported zero vulnerabilities.
- Chromium with synthetic responses exercised a signed-out link, denial, a board outside the first page, picker changes and copy at 360 px width. Apple Core Image decoded the rendered QR screenshot to the exact expected URL.
- Apple container 1.2.0 with the pinned stack passed `python3 src/Build/demo.py up --recreate` and `python3 src/Build/test-apple-containers.py`. Manifest list `sha256:fd90e52aba25e45032a4b98cd445664a3fce61db60e42f5792828b7227a16e37`. Malformed board paths returned 404 before and after restart. The regular HTTPS demo served the same shell at a well-formed board link, and unauthenticated board data returned 401. The final adjustment that delays the picker until an off-page link resolves was verified on the host only.

### Board link review and rebuild

Aligned browser and server route-prefix matching after review. Isolated Chromium verified `/Boards/{id}` survives the sign-in link, resolves the correct board outside the first picker page and normalizes to the lowercase route. Core Image decoded its QR code. On Apple container 1.2.0, removing only the previous `personaltaskboard:phase0` and `personaltaskboard:demo-proof` tags reclaimed 50.74 GB. The regular demo volumes were retained.

`bash src/Build/verify.sh`, `python3 src/Build/demo.py up --recreate` and `python3 src/Build/test-apple-containers.py` passed on the reviewed tree, including the picker timing change. Runtime digest `sha256:d6ae397916b1d717ef78517c24dc3819d99287922dec99ee66326d5752253bd8`. The Windows guide's Bash examples were syntax checked on macOS. No Windows execution is claimed.

### Device refresh interval (R5.3)

Board setup offers 5 (default), 10, 30 and 60 seconds. The preference stays in the browser. Board and card activity polling pause offline or hidden and resume on reconnect or visibility change. Switching timers is independent of choosing a board, so it does not reset the New card draft.

`bash src/Build/verify.sh` passed including Node tests for preference validation, non-overlapping ticks, hidden/offline behavior and listener cleanup. Isolated Chromium with synthetic board responses and a controlled clock verified the default, a change to 30 seconds during New card, draft preservation, reconnect and persistence through reload. The [Windows guide](windows-wslc.md) also produced a temporary Containerfile with both pinned digests in the host staging check.

Apple container 1.2.0 passed `python3 src/Build/demo.py up --recreate` and `python3 src/Build/test-apple-containers.py`. The demo runtime digest was `sha256:1299f338035f5c46c82d8d0b302aec91fa906b9594d53db667aedf36586c3f41`. The smoke image digest was `sha256:fe32bc99dd777e90809bfb31acb584bb55e7824383ac3e0daf5b2dc2d7abcb26`. The HTTPS mixed-case board route matched the built shell, readiness returned 200 and `python3 src/Build/demo.py check` passed after deleting the disposable smoke image.

Refresh review fixed overlapping initial ownership reads, distinguished failed checks from loading and separated the offline warning from dismissible notices. Node regression checks and isolated Chromium covered delayed initial reads, reconnect during polling, draft preservation, ownership failure and recovery. The reviewed tree passed `bash src/Build/verify.sh` and `python3 src/Build/test-apple-containers.py` on Apple container 1.2.0 including restart, digest `sha256:419350d6a2ad024507fd1edc70397fd1ab9522fa6552ab31fa13f33d4acf5f9d`.

### Same-column priority (R2.6)

On an unfiltered board, drag a card onto the top or bottom half of another card in its column. The highlighted edge indicates before or after. Dropping in a different state invokes Move and appends the card at the bottom, including when the state is empty. Touch scrolling never initiates ranking. The priority arrows in card details remain available for touch and keyboard input.

Both same-column ranking controls send the source ID, anchor ID, placement, source metadata revision and column order revision to `/api/v1/cards/rank`. Dragging retains the revisions from drag start even across a background refresh. A 412 refreshes the board for review without automatic resubmission. Reader, cross-column, external and filtered drags cannot submit a rank change. The server independently checks permission, revisions and current anchor membership.

Node tests exercise the payload, self and cross-boundary rejection and missing revisions. Isolated Chromium using synthetic API responses verified native dragging, same-column ordering, rejection of cross-column ranking, stale response handling, keyboard ranking, filter and Reader restrictions. Touch emulation at 1920 × 720 verified scrolling without writes and a 44 px or larger priority control. Physical touch hardware and Edge remain unverified.

A mid-drag poll changed the fixture's order revision. Chromium sent the original revision once and reported the conflict. Host verification (`bash src/Build/verify.sh`), demo recreation (`python3 src/Build/demo.py up --recreate`) and Apple container 1.2.0 checks (`python3 src/Build/test-apple-containers.py`) passed, including restart. Runtime digest `sha256:8c2ae564fad52f010df95944ad2f7b661392a9c3187c9d5da74102fc103a4b44`. The HTTPS demo served the built index and returned readiness 200.

After review, a separate Chromium fixture changed card metadata during keyboard ranking. The editor kept the unsaved description, advised copying drafts before Reload and sent no automatic retry. The reviewed build passed host verification and Apple ARM64 restart checks on Azure Linux distroless-extra (image `sha256:4ee6ca72570b0e94c5393a192666caacdcd3df7185445275bd426c95a1957ee5`). The recreated demo passed trusted HTTPS readiness and authentication boundary checks.

### Stale column continuations

If Load more returns HTTP 409, the UI discards the rejected cursor and refreshes the board once to its previously loaded depth. It warns the user after a successful refresh and waits for another explicit Load more. A failed refresh keeps its own error.

A synthetic Chromium fixture returned 50 cards, rejected the continuation, then replaced the first card on refresh. The obsolete cursor was requested once. The next explicit Load more appended card 51 to the refreshed order. This was a browser fixture, separate from the SQLite cursor invalidation proof.

Review added a 100-card Chromium fixture. Both automatic recovery and a 409 followed by 503 and manual Refresh rebuilt two pages. The failed refresh retained the 100 visible cards, showed the error and removed Load more. An explicit third page then produced 150 distinct cards in the expected order. Host verification and Apple ARM64 restart checks passed with `bash src/Build/verify.sh` and `python3 src/Build/test-apple-containers.py` (image `sha256:ca2639be4b63790760a8db464b279d4dc5eb451a24a27d479a2fab95f10cf26a`).

### Reader card controls

The board uses the existing human Contributor capability (`canOrganize`) for card controls. Readers can inspect and copy text, reload a card and open history. If a refresh reports reduced access, the editor retains drafts for copying and blocks saving. Server authorization still checks each command and its column restrictions.

The frontend build and four Node tests passed. Synthetic Chromium checks covered Reader fields and controls, Contributor editing, a downgrade during editing with the draft intact, dragging and stale pagination. These are UI checks with simulated permissions.

A Reader downgrade takes effect when the current board settings arrive, even if a column subsequently fails. A pending card write can then be reconciled through Refresh saved cards and explicit confirmation, without resending it. In separate Chromium fixtures a column returned 503 during a downgrade with a draft, and a ranking request returned 503 before a downgrade. The draft stayed readable, the rank POST count stayed at one, and reconciliation restored board navigation.

The reviewed build passed `bash src/Build/verify.sh` and `python3 src/Build/test-apple-containers.py` on Apple container 1.2.0, including Linux ARM64 startup, isolation and restart (image `sha256:58f4cafab577dbeffbbc21a90cecae78206b9ae4a67656c9132a73129b2f7b2c`).

### Ownership checks in card details

An explicit unclaimed activity response enables protected edits for Contributors. Pending, incomplete or failed ownership checks keep content and moves locked while leaving the draft visible. A claim without a worker display name falls back to the principal. Updating tags or priority remains independent of the claim. Moving a card triggers a fresh activity read. The server remains authoritative for every write.

The frontend build and nine Node tests passed. Simulated Chromium activity responses covered a 503, recovery to unclaimed, a new claim without a worker display name, and another failed read. The draft survived and tag and priority controls stayed available. No live agent was used.

Ownership review added a contradictory principal-name case and a Chromium disconnect test. A delayed unclaimed response was held across offline and online events. A fresh check returned a live claim before the delayed response was released. The draft stayed intact and protected editing remained locked.

The first host verification stopped in the OAuth proof when an operation-context request returned a non-JSON response. The root cause was not established. A complete rerun of `bash src/Build/verify.sh` passed without changes, including nine frontend tests.

Apple container 1.2.0 passed Linux ARM64 proofs, isolation and restart checks with `python3 src/Build/test-apple-containers.py` on image `sha256:f552645fc92e59de245c170c1cc89660be2a5991db2642407b16c357d81ce17f`.

### Interrupted save preparation

The browser checks for disconnects while obtaining column revisions for a move and requesting an operation context. If the connection breaks before the mutation is sent, the user must start the save again. If the mutation was already sent and its result is unknown, Retry original save stays disabled offline. Reconnecting alone never replays a write.

The frontend build and nine Node tests passed. Controlled Chromium checks held an operation-context response across a disconnect and observed zero ranking writes. A separate simulated 503 after submission produced no automatic retry on reconnect. Explicit retry sent the original body, including the operation nonce. Ownership reconnect, Reader reconciliation and drag regression checks also passed.

The reviewed build passed `bash src/Build/verify.sh` and `python3 src/Build/test-apple-containers.py` on Apple container 1.2.0 including Linux ARM64 isolation and restart (image `sha256:1464a87ca58351fa6cceaaacebbecfa00916d5a8a9af4460689b284ee825a036`). Fresh Chromium captures matched all three README images byte for byte. The API snippets ran against simulated responses and refused a write after switching boards.

### Keyboard focus in short card dialogs

Reverse tabbing could put the title or Save changes behind the sticky header. New card and Card details now scroll focused controls into view when focus or dialog size changes. At 400 CSS pixels of viewport height or less, the header and notifications scroll with the form.

The frontend build and nine Node tests passed. Chromium opened New card at 1920 × 720, then resized to 360 CSS pixels wide at heights of 255, 310, 500 and 720. Both Tab and Shift+Tab traversed the create and edit dialogs with focused controls fully inside the dialog and their centers unobscured. The edit draft survived. Touch scrolling, offline retry and ownership reconnect fixtures passed, and all three README screenshots remained byte-identical. Reduced viewport height simulates limited space. Physical on-screen keyboards and Edge remain unverified.

The reviewed accessibility and search build passed `bash src/Build/verify.sh` and `python3 src/Build/test-apple-containers.py` with Apple container 1.2.0, Linux ARM64 isolation and restart on image `sha256:6e46c11b06b72433e0266c3238d3ad24b68ed4028078d39b7514bc13cc8327ba`. Chromium repeated the eight keyboard checks, touch ranking, reconnect and offline retry. The three README images still matched byte for byte.

### Right-aligned notifications and demo verification

Board notifications share a bottom-right stack, including success messages. Dialog messages align inside their own form. Text stays left-aligned. Chromium measured a 12 CSS pixel right inset for information, warning and error messages at widths of 360 and 1440. Dismissal, timeout, polling and keyboard checks passed.

The first `python3 src/Build/demo.py up --recreate` stopped at the OAuth credential rotation race assertion. The unchanged rerun passed the assertion and completed the Apple container build. The first failure remains unexplained. Runtime manifest list `sha256:d2313c977a5bc3d864a57c6247c409b9bc25bd99a9f57add27e0a3c826fe416f` passed trusted HTTPS, UID, isolation and resource checks. The served HTML, JS and CSS matched the local build byte for byte. Readiness returned 200 and anonymous board access returned 401.

Review verification passed on the host with `bash src/Build/verify.sh`, including credential rotation. Apple container 1.2.0 reused cached build layers for the same runtime digest. Fresh `python3 src/Build/test-apple-containers.py` isolation and restart checks passed. Chromium reconfirmed notification alignment, keyboard dismissal and all README images. The revised contract checker rejected a removed edit route and a tag schema substituted for the edit request. OpenAPI validation passed again after adding nonblank text constraints.

### Human Admin override of a claimed card

`GET /api/v1/cards/{id}/activity` includes `adminLease` only for the direct human installation Admin while the card has a live claim. The field is omitted for Readers, Contributors and unclaimed cards. It is a revision check, not an authorization credential. The application checks Admin authority again inside the edit transaction.

For a deliberate override, review the worker and card from that same response. Submit `POST /api/v1/cards/edit` with the intended title and description, the card ID, a fresh operation context and nonce, and these fields.

| Edit field | Value |
| --- | --- |
| `expectedContent` | Unchanged `card.contentState` |
| `expectedLease` | Unchanged `adminLease` |
| `overrideReason` | Nonblank explanation recorded in history |

A successful override edits the card and ends the claim atomically. If the lease has changed or ended, HTTP 412 requires a fresh review. Never retry automatically with a replacement revision. The normal card editor remains locked while claimed.

In **Card details**, the human installation Admin can select **Override claim…**. Enter a reason, review the worker and edit the content. **End claim and save** checks ownership and content again before asking for confirmation. The command uses the revisions reviewed when the override began. A changed claim requires a new review. Cancel override removes the reason and keeps the card text. Routing tags and priority use their own commands.

The host suite exercised the HTTP endpoint using an isolated identity provider and an MCP claim. It checked omission for an unclaimed card, a Reader and a Contributor, rejection of a Contributor with a known revision, rejection of blank reasons and stale leases, and a successful Admin override. The updated OpenAPI document passed structural validation.

A fresh Linux ARM64 build with `python3 src/Build/test-apple-containers.py` on Apple container 1.2.0 passed the HTTP and MCP checks, the ended-lease SQLite regression, credential rotation, isolation and restart. Image digest `sha256:254f1328ee2c93eb217ac96b19dead6002cb68ea79c0da4deca83f329488c6d0`.

The UI build passed `bash src/Build/verify.sh` including ten frontend tests and `python3 src/Build/test-apple-containers.py` including Linux ARM64 restart and isolation (image `sha256:95ab02c24eae49db5f32a74e6a3b0c298c0dce07e4fe8093a8f80c3c6bbe5f16`). Chromium with synthetic responses covered blank reasons, confirmation cancellation, successful submission, changed lease, failed ownership read, HTTP 412, draft retention and Reader downgrade. At 360 × 420, emulated touch also passed confirmation and changed ownership checks. No live claim was modified.

Review added retry and reconciliation inside Card details. A Chromium fixture dropped the override response, then verified that an explicit retry sent the original body and nonce, preserving a newer title and unsaved tags. Touch, conflict, Reader and offline checks passed. The reviewed build passed `bash src/Build/verify.sh` and `python3 src/Build/test-apple-containers.py` on Apple container 1.2.0 including isolation and restart (image `sha256:bc88fb5c9928cebc0b15169daa6d3b21fd41d854b759ce41cb70486db8c5b5d9`).

### Release a claim without editing the card

In **Card details**, a human installation Admin can select **Recover claim…**, enter a reason and confirm **Release claim**. This releases the worker’s claim in place. It preserves card content and priority, leaves the work unassigned and records the reason in history. Use **Override claim…** when the same transaction should also save edits.

For an active claim, an Admin’s activity response includes `adminRecovery`. Send its `ifMatch` value verbatim, including the quotes, in the `If-Match` header of `POST /api/v1/admin/claims/{claimId}/recover`. Use the human session and CSRF token. The JSON body contains `operationContext`, `operationNonce` and `reason`. On HTTP 412, review ownership again. If the response was lost, retry the identical request with the original nonce and header.

The isolated HTTP proof uses an MCP worker and checks Contributor denial, CSRF, missing and wildcard validators, blank reasons, replacement claims, unchanged card data and one history entry across replay. Synthetic Chromium checks covered cancellation, changed ownership, successful release and identical retry after a dropped response. No live worker was interrupted.

`bash src/Build/verify.sh` passed, including 11 frontend tests. The human draft passed OpenAPI 3.1 validation. Apple container 1.2.0 passed `python3 src/Build/test-apple-containers.py` with Linux ARM64 image `sha256:8b669539fdc54411446d1834716ff2e65b7ce4a88505d1fc7e6e902afd5f08fa`, including isolation and stop/start checks. The disposable smoke test does not exercise live sign-in.

### Worker results in card history (R3.3)

Open **Card details → History** to see the summary and references under **Work finished**. The HTTP history endpoint and MCP `card_history` return the same optional `completion` object with a nullable `summary` and an array of `links`. Either can be supplied independently. The browser renders summaries as plain text and displays the same canonical HTTP(S) URL it opens in a new tab. It skips malformed and credential-bearing destinations. The server never fetches references.

A finish records one result per transaction using the generation and change number as its internal text ID. Reading history also checks the card, principal and session. Existing random IDs need no rewrite. For those records only, the reader looks for a single completion matching the card, session and millisecond and checks the principal. Ambiguous older results stay in storage and appear as a null completion. Event order and paging still use the immutable ordinal.

Host verification with `bash src/Build/verify.sh` passed, including 12 frontend tests, rollback, replay, independent summaries and links, same-time legacy results and matching HTTP/MCP responses. The human contract passed OpenAPI 3.1 validation. A synthetic Chromium touch check at 360 × 520 verified literal markup, rejected unsafe destinations, a long wrapping link with a 44-pixel minimum target and no horizontal overflow.

Apple container 1.2.0 passed `python3 src/Build/test-apple-containers.py` on Linux ARM64, including application proofs, restricted writes and restart checks. Image digest `sha256:86bdc7a693e96448a65322ca385656326e402560c8dfcca22edfcfc509221708`.

Review made pending recovery requests explicit in the frontend so a conditional write to another endpoint cannot trigger recovery-specific handling. After this change, the frontend build, 12 Node tests, contract checks and OpenAPI validation passed. Synthetic Chromium checks passed for recovery, changed ownership, dropped responses, override and offline retry, Reader access and touch history.

### Soft delete and restore API (R2.8)

Only a signed-in human installation Admin can use these routes. No worker tool grants this authority. The browser checks the `canManageDeletedCards` capability returned by board settings. The server independently verifies the caller on each request.

In **Card details**, save or discard drafts and recover any active claim before selecting **Delete card**. Confirm the title. In **Deleted cards**, select a title to review the description, tags and **History**. Select **Restore card** and confirm the destination. If the former state was removed, choose a replacement first. A stale page requires a reload. An interrupted write offers **Retry original save** with the same nonce and revisions.

| Method and path | Behavior |
| --- | --- |
| `POST /api/v1/admin/cards/delete` | Hide an unclaimed card. Recover a live claim separately before deleting. |
| `GET /api/v1/admin/boards/{id}/deleted-cards` | Return up to 50 deleted cards in ID order with `formerStateRemoved` on each entry. Pass `nextCursor` as `cursor`. Restart after HTTP 409 if the set, former state or generation changed. |
| `POST /api/v1/admin/cards/restore` | Restore the same ID, content, tags and history, unclaimed and last in the destination state. |

Both writes require a CSRF token, a strong `If-Match` header and a body with `operationContext`, `operationNonce`, `cardId`, `expectedContent`, `expectedMetadata` and `expectedOrder`. Take the card revisions from `contentState` and `metadata`. Copy `contentIfMatch` verbatim, including quotes, from the activity response for deletion or the deleted-card entry for restoration. It must identify the same revision as `expectedContent`. A missing header returns 428, a wildcard returns 400 and a mismatch returns 412. For deletion use the current source order. For restoration read the deleted entry and send `destinationColumnId` and the destination order from `GET /api/v1/columns/{id}`. When `formerStateRemoved` is false, the destination must equal the former column. Otherwise the stored column ID is only a foreign-key placeholder. Require an explicit choice from the same board.

Each transition advances both card revisions and the affected column order, and records an attributed history event in the transaction. Pre-delete edits cannot overwrite a restored card. On a stale revision, reread and review. After a lost response retry the original request unchanged. There is no permanent purge.

`bash src/Build/verify.sh` and `python3 src/Build/test-apple-containers.py` passed on the host and in Apple container 1.2.0 (Linux ARM64 image `sha256:ea4966d8c0cd8e4d224c90864e08450bc33e9dfbe480cc5f809ef86110b21e65`). The proofs used disposable SQLite and isolated HTTP identities. They covered claim protection, Reader and Contributor denial, stale revisions, replay, restoration after state removal, history visibility and a 51-card traversal interrupted by restoration. The human OpenAPI 3.1 document passed validation. No demo cards were modified.

With the UI added, `bash src/Build/verify.sh` passed including 14 frontend tests. The final permission visibility guard also passed a frontend rebuild and synthetic Chromium touch checks at 375 × 620 covering cancellation, draft and live-claim locks, member restrictions, deleted history, destination choice, stale pages, conflict and dropped-response retries. `python3 src/Build/test_container_context.py` passed five checks. `python3 src/Build/test-apple-containers.py` passed with Apple container 1.2.0 image `sha256:0cd9b3fc2497f61b11a5eb88bffbd888a92e7a71beccbe9faf75a7837c2b9e72` (95 MB) and three staged frontend files totaling 308,267 bytes. The existing 107 MB demo passed `python3 src/Build/demo.py check` without redeployment.

Review added strong content validators to both lifecycle requests and shared the bounded history and deleted-page cursor decoder. Host verification, OpenAPI validation and synthetic Chromium touch checks passed, including the original validator on retries. The HTTP proof checked missing, wildcard and mismatched validators. Apple container 1.2.0 passed the Linux ARM64 suite, isolation and stop/start checks with image `sha256:0de27e9728029b4897c22dcfe80c160be4f373cb22636b10193d830994588a1a`.

### Board and state management HTTP contract

Use `GET /api/v1/boards/{id}/states` to obtain the board, its columns and the current permissions. Each path below uses POST under `/api/v1`. All seven requests use the session, CSRF protection, operation context and nonce. Supply revision objects unchanged.

| Path | Fields beyond the operation envelope | Access |
| --- | --- | --- |
| `/setup` | `name` for the initial board. Returns the existing initial board on subsequent setup. | Human Admin |
| `/boards` | `name` for a separate board | Human Admin |
| `/boards/rename` | `boardId`, `name`, `expectedAdministration` from the board | Human Admin |
| `/states` | `boardId`, `name`, `expectedAdministration` from the board | Board-wide Contributor or Admin |
| `/states/add` | `boardId`, ordered `names` array, `expectedAdministration` from the board | Board-wide Contributor or Admin |
| `/states/rename` | `columnId`, `name`, `expectedAdministration` from the intermediate column | Contributor with access to that state or Admin |
| `/states/reorder` | `boardId`, `columnId`, `anchorId`, `before`, board `expectedAdministration` | Board-wide Contributor or Admin |
| `/states/remove` | `boardId`, `columnId`, `destinationId`, board `expectedAdministration`, `expectedSourceOrder`, `expectedDestinationOrder` | Board-wide Contributor or Admin |

The response includes `data.board`. When returned, `data.columns` contains only the affected columns. For removal it contains the updated destination. Reload settings for the complete layout after a conflict. State removal requires a distinct same-board destination even if the source is empty. A live claim blocks removal.

The 27-operation draft passed OpenAPI 3.1 validation and `python3 src/Build/check-contracts.py`. The new HTTP proofs used isolated identities to verify batch ordering, private-board denial, stale board revisions, missing and stale order checks, and readback after removal. Both `bash src/Build/verify.sh` and `python3 src/Build/test-apple-containers.py` passed. Apple container 1.2.0 verified Linux ARM64 image `sha256:3e3fbc0a4280351ea4289e7ebbbda94692218f43b8d4fe873f0b8476490469a2` including isolation and restart.

### Moving between states by drag

On the unfiltered board, a Contributor or Admin can drop an unclaimed card anywhere in another column. The highlighted column says **Move to bottom**. The move uses the same `/api/v1/cards/move` operation as **Card details → Move**, with the card content revision and both column order revisions captured when dragging began. The server checks ownership and permissions at commit. A conflict refreshes the board without silently retrying. Same-state drops still use ranking anchors. Touch scrolling cannot initiate a drag.

### Board setup conditional writes

For `POST /api/v1/cards/move`, copy the card’s `contentIfMatch` to `If-Match` and pass `contentState` as `expectedContent`. Use the source and destination pages’ `orderRevision` values for `expectedSourceOrder` and `expectedDestinationOrder`. The header is optional for compatibility with existing v1 clients. The server rejects a supplied validator for a different resource or revision. An interrupted retry must preserve the header, operation context, nonce and body.

Board and column representations in HTTP expose `administrationIfMatch`. Send this value with its quotes in `If-Match` for board rename and state changes. Use the column validator when renaming an intermediate state and the board validator otherwise. Board setup retains the original header on an interrupted retry. Existing v1 clients can still use only the required `expectedAdministration` body revision. A supplied header must match it. Malformed, weak, multiple or wildcard validators return 400 and mismatched revisions return 412. The application checks the revision against storage in the mutation transaction.

### Verification of cross-state drag and conditional board setup

`bash src/Build/verify.sh` passed, including 15 frontend tests. The isolated HTTP proof verified weak, multiple, wildcard and wrong-resource rejection, fresh validators and exact replay. The OpenAPI 3.1 validator and contract checks passed. Synthetic Chromium checks covered drops on a card and an empty state, claim denial, stale orders, mid-drag polling, keyboard ranking, Reader and filter restrictions, and fresh board and column validators after rename. Emulated touch scrolling sent no writes. These were not physical device or live Google-session tests.

`python3 src/Build/test-apple-containers.py` passed Linux ARM64 application proofs, isolation and restart checks on Apple container 1.2.0 with image `sha256:8c4704fa94389862fd703667cc47b7960cc64d12b6236f389acee19d38afa612`.

Review extended conditional checks to both movement controls and consolidated local drag validation. The host and Linux ARM64 HTTP proofs rejected a board validator and wildcard on Move and verified a new content validator after a successful move. Chromium verified the original validator during a mid-drag refresh. The reviewed Apple container 1.2.0 build passed the same isolation and restart checks with image `sha256:fb272e747cd2f776f962992bbdb0c115b8d2a609dc984553c200648007a30200`.

### Conditional card changes

Keep the validator together with its corresponding revision. The browser uses the following pairs from the card returned by the server. Existing v1 callers can omit the header for these four routes. The JSON revisions remain mandatory. The server rejects a supplied header that disagrees with the body before applying any changes.

| POST path under `/api/v1` | Copy into `If-Match` | Required revision fields |
| --- | --- | --- |
| `cards/edit` | `contentIfMatch` | `expectedContent` and, for an Admin override, `expectedLease` |
| `cards/move` | `contentIfMatch` | `expectedContent`, `expectedSourceOrder`, `expectedDestinationOrder` |
| `cards/tags` | `metadataIfMatch` | `expectedMetadata` |
| `cards/rank` | `metadataIfMatch` | `expectedMetadata`, `expectedOrder` |

A tag or priority change leaves the content validator intact. A content edit leaves the metadata validator intact. When an edit returns while tags are unsaved, the browser retains the original metadata revision and validator for that draft. A move can advance both revisions. For a lost response, retry the original request including its validator. On 412, reload and review before issuing another operation.

`bash src/Build/verify.sh` passed with 15 frontend tests. Isolated HTTP tests rejected swapped validators and verified independent revision changes. Synthetic Chromium checks covered interrupted edit retry with a tag draft, subsequent tag save, keyboard priority, drag and offline handling. OpenAPI 3.1 validation passed. Apple container 1.2.0 passed `python3 src/Build/test-apple-containers.py` including Linux ARM64 proofs, isolation and restart with image `sha256:2dee9ac302e82f5b4fb7d27da80f35c517b12da029123ef98a85b943080a3adb`.

On retry, a confirmed tag or priority write updates the open editor’s metadata revision and validator together if the editor still has the submitted revision. Newer tag drafts survive confirmation. Review reruns passed the same host and Apple checks with image `sha256:16029a59ba8bc8c9ab910f2af9c357ff1b37da7f5b4c3d266f4076199b91eeb4`. Six synthetic Chromium scenarios passed on the rebuilt assets, including interrupted tag save followed by priority change. These fixtures did not exercise live Google sign-in.

### Setup navigation verification

`bash src/Build/verify.sh` and `python3 src/Build/test-apple-containers.py` passed with the recorded stack and Apple container 1.2.0. Linux ARM64 image `sha256:7140c307ee101ddeb76aa2b08c9d79e9da3510d4fe99e756f6c1c717e0a025fc` passed isolation and restart checks. Synthetic Chromium tests covered switching sections with a draft, board and state revisions, 360 px layout, Escape and focus return, agent configuration, member restrictions, stale pages and restore retries. No live registration or demo data changes were involved.

### Column accents

In **Board setup → States**, select the dot beside a state. The [palette preview](column-accents.html) shows the 25 choices. A selection immediately adds a 10 px dot beside the column heading. **No color** restores the default. Escape dismisses the picker and keeps setup open. The state name, card surfaces and notification colors stay unchanged.

Readers can personalize their own view. The browser stores palette names by account, board and stable state ID. Renaming a state preserves its accent. A new state with the same name gets its own ID and starts without an accent. Clearing site storage resets the preference. If saving fails, a warning explains that the choice is temporary. No color data enters board revisions, history, snapshots, HTTP requests or MCP responses.

`bash src/Build/verify.sh` passed with 17 frontend tests including palette contrast and preference validation. Synthetic Chromium checks at 320 px and desktop width covered 44 px targets, fixed and intermediate states, clearing, reload, keyboard dismissal and absence of board writes. Apple container 1.2.0 passed `python3 src/Build/test-apple-containers.py` with Linux ARM64 image `sha256:4eeb0220b2c9b6ce11af754af73e2c61a6e1adce25bf65b797a68964f9f51c26` including isolation and restart.

### Board grants

A signed-in installation Admin can use `POST /api/v1/grants` to grant access to an existing enabled principal. This endpoint changes access immediately. It does not issue invitations. Use the stable principal ID and board ID. Each request requires CSRF protection and a fresh operation context and nonce. Retry an uncertain request with the same body and headers.

For example, to create a Reader grant limited to one state, send the following JSON after replacing the placeholders.

```json
{
  "operationContext": "<issued context>",
  "operationNonce": "<fresh 32-character hex nonce>",
  "principalId": "<enabled principal ID>",
  "boardId": "<board ID>",
  "role": 1,
  "columns": ["<state ID>"]
}
```

Role 1 is Reader and role 2 is Contributor. Installation Admin cannot be assigned here. Always send `columns` explicitly. A null value includes every column, including future columns. An empty array selects none. A replacement grant must repeat the intended column scope. For worker restrictions, omit `claimSources` and `moveDestinations` to preserve existing selections. Explicit selections use `all` and `columns` as described in OpenAPI.

On creation omit both revision inputs. For an update, copy `data.grant.administration` into `expectedAdministration`. If sending `If-Match`, use the quoted `data.grant.administrationIfMatch` verbatim. The board’s revision cannot authorize a grant change. A duplicate create or missing update revision returns 428. A stale revision returns 412. Review current access before issuing a new change.

`bash src/Build/verify.sh` passed including 18 frontend tests. The isolated HTTP proofs cover Reader and Contributor denial, duplicate creation, CSRF, rejection of Admin role assignment, missing and stale revisions, a mismatched board validator and successful grant replacement. OpenAPI 3.1 validation passed. Apple container 1.2.0 passed `python3 src/Build/test-apple-containers.py` on Linux ARM64 with image `sha256:a2667e96b661809dba39356f308c45bae4956949eb674b20b7b70ad80e7c54ed`, including isolation and restart. No live memberships changed.

### Saving card details

Use **Save changes** at the bottom right for title, description and routing tags. The button is available to editors and enables when there are changes. Move and priority remain separate commands. While a worker owns the card, a tags-only change leaves the claim intact. If the text locks after editing begins, the same button changes to **Save tags** when tags are edited. The unsaved text stays in the editor. An Admin override uses **End claim and save** in the same position and still requires a reason and confirmation.

A combined save sends the content edit first, followed by tags using the original metadata revision. Only changed fields trigger their respective commands. The two writes are independent. A failed edit leaves tags unsent. If text succeeds and tags fail, the editor keeps the tag draft and reports the partial save. Retry an uncertain operation with **Retry original save**. After confirming an interrupted text edit, review and save any remaining tags.

Single-save verification passed with `bash src/Build/verify.sh` and Apple container 1.2.0 running `python3 src/Build/test-apple-containers.py` on Linux ARM64 image `sha256:18448b3c499b06196633e6da2783f93160b260f51bf2d4950a9fb26de9387b1c`. Synthetic Chromium checks covered combined and tags-only saves, tag conflict after content success, response loss, override, ownership, offline retry and right alignment at 320, 375 and 800 px.

Review reruns of eight synthetic Chromium scenarios passed, including a worker claiming a card during editing. Saving the tags issued only the tag write and retained the text draft.

### Viewing board members

Installation Admins can open **Board setup → People → Authorized Users** to inspect explicit human grants. The list shows stable principal IDs, roles, disabled accounts and allowed states. All states and no states are distinct. Automatic Admin access does not create a row. Agent registrations remain under AI Agents. Reload members to check for access changes.

`GET /api/v1/admin/boards/{id}/members` accepts a limit of 1–50 (default 50) and an optional URL-encoded cursor. Each entry includes the enabled flag and grant with its own administration revision and validator. No Google subject, email or credential is returned. Current human Admin authority is required on every page. Inaccessible boards return 404. Invalid cursors return 400. A change to the human grants or restore generation invalidates traversal with 409. The browser discards stale results before offering reload.

`bash src/Build/verify.sh` passed including 18 frontend tests and isolated HTTP coverage for Reader and Contributor denial, agent exclusion, pagination and stale traversal. OpenAPI 3.1 validation passed. Synthetic Chromium checked the 320 px view, restricted and empty scopes, disabled status, pagination, stale clearing and Reader visibility. The cursor version accounts for [removed grants](#removing-a-member) as well as current grants.

Apple container 1.2.0 passed `python3 src/Build/test-apple-containers.py` for Members on Linux ARM64, including isolation and restart, with image `sha256:5a95b527f45558bb3b8bb92d263c99c43799da6c093f3930fea068968e297c57`. OpenAPI validation and the mobile Members, board setup, agent and color browser checks passed.

### Changing a member’s role

Under **Board setup → People → Authorized Users**, locate an existing grant by its stable principal ID. Choose **Make Contributor** or **Make Reader** and confirm the principal, board and role. A disabled account cannot be changed from this panel. Installation Admin status, invitations, agent access and state selection are separate from this action.

The client submits the grant’s own revision and quoted validator to `POST /api/v1/grants`. It sends the existing state selection verbatim, preserving the distinction between all states, an empty selection and specific states. Missing scope or revision data disables the action. Worker-specific restrictions are omitted so the service preserves them.

After a change or a stale revision, the list reloads from the first page. Review the refreshed grant before trying again. If the response is lost, close setup and use **Retry original save** to reuse the same operation. Reopen People to review access.

Role editing passed 20 frontend tests in `bash src/Build/verify.sh` and Apple container 1.2.0 verification via `python3 src/Build/test-apple-containers.py` on Linux ARM64 image `sha256:eca4ea7c182c1ed5f19b2f4b41f6c990d1b1df2a0bedf22ee60ff97835f8eaf9`. A synthetic mobile browser tested cancellation, disabled accounts, both role changes, state scope, pre-send failure, stale revisions and lost-response retry. No live grants changed.

### Reordering states in Board setup

Under **Board setup → States**, drag an intermediate state by its left handle onto another intermediate state. Dragging down places it after that state. Dragging up places it before. Alternatively, tap the handle and choose **Move up** or **Move down**, or focus the handle and use the arrow keys. Ready and Done stay fixed. The color and remove actions are on the right. Color is personal and ordering is shared.

`POST /api/v1/states/reorder` uses the current board administration revision, operation context, nonce and CSRF protections. It requires board-wide human Contributor access or a human installation Admin. The required boolean `before` selects placement relative to the anchor. Omitting it returns 400. Both state IDs must be distinct intermediate states on the same board. A change records `state.reordered`, advances board administration and returns the ordered columns. A no-op leaves the revision unchanged. A stale request returns 412. Reload setup and review the order before retrying.

SQLite uses the existing intermediate-state row order in a single transaction. State IDs, card positions, grants, claims and per-state revisions stay intact. A future logical snapshot must serialize the ordered states, never physical SQLite row identifiers.

`bash src/Build/verify.sh` passed with 20 frontend tests and SQLite and HTTP checks for permissions, fixed endpoints, stale writes, replay and preserved state revisions. OpenAPI 3.1 validation passed. Synthetic Chromium verified mouse drag, arrow keys, tap controls, draft preservation and 320 px layout. Apple container 1.2.0 passed `python3 src/Build/test-apple-containers.py` on Linux ARM64 image `sha256:d4e020ee2459f609937f55fa851d03668b9c40ba1d0dd1a08ee470ebdef00a91`, including isolation and restart.

### Managing multiple Codex registrations

Board setup lists registered clients separately with role and public ID suffix. Expand one to inspect its configuration or use Connect AI Agent to register another. The revocation prompt includes the ID suffix and warns that disabling a client affects every board.

A 320 px simulated Chromium session opened an existing Contributor with the keyboard, added a same-name Reader, checked the two login scopes, copied configuration and revoked only the new registration. The original row remained available. These checks used simulated responses and changed no live grants.

The optional [agent setup browser proof](../src/Tests/Web/agentSetup.browser.cjs) passed against the production bundle with Node 24.3.0 and Playwright 1.58.2 Chromium. From the repository root, run `bash src/Build/verify.sh`, then `node --test src/Tests/Web/agentSetup.browser.cjs` with Playwright available via Node's module path and its Chromium browser installed. For an isolated tool installation set `NODE_PATH` to its node_modules directory and `PLAYWRIGHT_BROWSERS_PATH` to its browser cache. The proof intercepts requests, holds the registration response during a second tap, verifies one submission and checks text selection when clipboard access is denied. It does not require a demo or Google credentials.

### Private-agent state permissions

Private agent creation and access editing support independent claim-source and move-destination selections per board. Omitted update fields preserve previous restrictions; new grants default to all authorized states. Changes revoke connections and pending authorizations, while no-op edits do not. Existing schema 6 stores these selections without migration.

On 2026-12-29, `bash src/Build/verify.sh`, the agent setup Chromium proof, and `python3 src/Build/test-apple-containers.py` passed with a dirty worktree based on `2cac60b742484955a977dcdf41de8b5c3137ec7c47aacdad0ee3f19b1fe7f252`. The focused backend proof exercises delegated claim, create and finish enforcement, empty selections, ownership ceilings, no-op/revocation, replay and legacy omission; HTTP and browser fixtures exercise saved selections and lost-response retries. The Linux ARM64 smoke image was `sha256:d0194837dd2f20d378e3e080144e989aad0938945460070c35d0364a9edb6bd2` using the pinned SDK 10.0.405 and ASP.NET 10.0.16 stack. It reported UID/GID 1654, zero capabilities, NoNewPrivs 0 and Seccomp 0. This is not live-client or durable-volume recovery evidence.

### Editing during polling

Run the browser proofs with `node --test --test-concurrency=1 src/Tests/Web/*.browser.cjs` using the Playwright setup above. Concurrent Chromium runs intermittently timed out on the verification host. The sequential run passed. The [editing proof](../src/Tests/Web/editPolling.browser.cjs) passed in touch-enabled Chromium at 1920 × 720. It scrolls to a card, edits its title and advances a controlled browser clock. Neither board state nor Ready cards are requested again through 4,999 ms. At 5,000 ms each endpoint receives one new request and the board displays another editor’s update. The selected card, scroll position and local draft stay intact. Save sends the original content revision and If-Match validator. A simulated 412 retains the draft. Canceling reload keeps it, and confirming reload replaces it without another write.

This exercises the production web bundle with intercepted responses. It does not establish server concurrency, physical touch keyboard behavior or branded Chrome and Edge compatibility.

The device settings test checks manual refresh at a nonzero scroll position, then selects 10, 30 and 60 seconds from Board setup while a new card is open. It verifies each interval boundary and checks that the last selection survives a board reload. Going offline keeps the draft editable and disables **Create card**. The test edits the draft offline and requests form submission directly. Neither board nor Ready polling continues while offline. Reconnecting refreshes both once and enables submission without sending a write. The test reproduced the previously enabled offline button before the fix. All three browser tests passed sequentially.

### Card details after a disconnect

Card details disables saving, changing priority and reloading while offline. The local draft stays open. On reconnect, a fresh ownership read determines whether content can be edited. If a worker claimed the card during the interruption, the title stays locked and the Contributor can save tags separately.

The touch browser proof reproduced an enabled priority button offline before the fix. It then verified that title and tag drafts survived a simulated disconnect, new claim and subsequent release, with no automatic writes. All four browser checks passed sequentially alongside 20 frontend unit tests.

### OAuth administration contract

The [human OpenAPI draft](contracts/human-v1.openapi.json) covers these administration operations. Service-account operations require a Google-authenticated human Admin; private client provisioning and status are also available to their owner. Writes require CSRF protection, an operation context and a nonce. Use the relevant resource’s administration revision for status, rotation or revocation.

| Route under `/api/v1/admin/` | Purpose |
| --- | --- |
| `POST agents`, `POST agents/status` | Register a separate identity or change its enabled status |
| `GET oauth-clients/{id}`, `POST oauth-clients` | Read client metadata or register a client for an existing identity |
| `POST oauth-clients/provision` | Create an agent, client and grant on one board in one transaction |
| `POST oauth-clients/status` | Enable or disable a client across boards |
| `POST credentials/rotate`, `POST credentials/revoke` | Issue a replacement credential or revoke an individual credential |
| `POST delegations/revoke` | Revoke one delegated grant |

Treat confidential issuance results as secrets. Never include them in logs or screenshots. Client metadata reads exclude secrets. Standalone client registration accepts confidential service accounts only. Private public clients are provisioned with `preauthorized=true` and a callback.

Always send `enabled` and `confidential` explicitly. **Omitting `enabled` disables the target** on the v1 status endpoints when the caller supplies a valid revision. Omitting `confidential` selects false, which is rejected for standalone registration and requires `preauthorized=true` for private provisioning. Use exact HTTPS callbacks or numeric HTTP loopback callbacks. Dynamic port matching applies only when explicitly enabled for loopback.

OpenAPI 3.1 validation passed. Existing paths and schemas were unchanged. The host verification script compares method and path pairs from the ASP.NET test server with the draft. All 39 operations matched. Isolated HTTP tests confirmed the registration and status defaults for both agents and clients. This checks route coverage and selected behaviors. It does not validate every response against its schema.

### People and invitations

Installation Admins open **Board setup → People**.

- **Authorized Users** shows explicit human grants, state restrictions and role changes. Installation Admins have implicit access.
- **Invites** creates a single-use link for a Google account email and all states on this board. Reader is the default. Choose Contributor explicitly to allow editing. Share the link privately. No email is sent.
- **Pending Responses** shows unexpired invitations awaiting acceptance. Show link generates another copy for the same invitation without extending its deadline. Cancel invitation invalidates all copies. To change a pending role, cancel the invitation first.

The recipient previews the board and role before accepting. A verified Google email must match, ignoring case. Membership binds to the stable Google issuer and subject. A second invitation cannot replace an existing grant. An Admin must use Authorized Users to change it. The localhost demo requires the recipient to use a separate browser profile on the same host.

The [HTTP contract](contracts/human-v1.openapi.json) includes Admin issuance, listing and cancellation, plus recipient preview and acceptance. The opaque token travels in a URL fragment, which the app removes before making API requests. If sign-in is required, the app temporarily saves the token in tab session storage across the Google redirect. Tokens travel to the API in POST bodies only. Preview requires a session and CSRF but grants no access. Keep invitation links, request bodies and issuance responses out of logs.

Set `Invitations:LifetimeDays` to 1–365 days, default 7. The deadline uses transaction time and stays fixed. Data Protection uses separate purposes for the recipient link and the encrypted issuance receipt. Only an opaque ID is used to match acceptance or cancellation to the issuance. The current SQLite implementation derives pending invitations from immutable audit events in the active installation generation. It needs no schema migration, but scans the generation’s journal. Review projection performance and exclude protected invitation material from portable exports before Phase 6. The grant, acceptance and retry result commit together. An old generation cannot redeem a link.

`InvitationProof` uses an isolated OIDC backchannel and real SQLite to check authorization, CSRF, email verification, tampering, replay, role preservation, expiry, cancellation and competing subjects. The 320 px touch browser test uses synthetic responses. Live two-account Google redemption remains open.

Verification passed with `bash src/Build/verify.sh` and `python3 src/Build/test-apple-containers.py` using the recorded stack in `src/Build/stack.json`. Linux ARM64 image `sha256:4097d566f535c08195b1b721e2ded928fde98c9ba236f8da83082d12d6dd742d` passed restricted-write and restart checks. All five Chromium cases passed with `node --test --test-concurrency=1 src/Tests/Web/*.browser.cjs`, including simulated sign-in navigation with the invitation token absent from request URLs.

If a pending receipt cannot be decrypted, the board’s invitation operations fail closed. Restore access to the original Data Protection keys or wait for that receipt to expire. Skipping unreadable receipts could allow duplicate invitations.

### Editing state access

In **People → Authorized Users**, open **Edit state access** for an enabled member. Clear **All current and future states** to choose individual states. Selecting every current state explicitly excludes future states. Clearing every state hides the states and retains board membership. Choose **Save state access** and confirm the board, principal and selection.

The client preserves the role and submits the existing grant revision and quoted validator. The API distinguishes unrestricted access (`null`) from no visible states (`[]`). A stale revision reloads the list for review. Closing the editor discards unsaved selections.

State access passed `bash src/Build/verify.sh` (21 frontend tests and 44 registered human API operations), all five serial Chromium fixtures and `python3 src/Build/test-apple-containers.py` with Apple container 1.2.0 and the recorded stack. Linux ARM64 image `sha256:937f56f119aa17e097de3deb4e903676360725f01f8084aa8f38fa90fbaa5e32` passed restricted writes and restart checks. The 320 px touch fixture verifies narrowing a Reader grant with its original validator.

### Removing a member

Under **Board setup → People → Authorized Users**, choose **Remove member** and confirm the principal and board. This removes the explicit human grant, including its state restrictions, even for disabled accounts. It leaves other boards and the account unchanged. Pending invitations are independent. Cancel any outstanding links separately to prevent rejoining.

`POST /api/v1/admin/members/remove` requires a direct human Admin session, CSRF protection, the operation context and nonce, board ID, principal ID and current grant administration revision. The UI also supplies the quoted grant validator in `If-Match`. A missing revision returns 428. An absent or replaced grant returns 412 for a fresh operation. Installation Admin and agent access are excluded.

SQLite deletes the grant and dependent selections in the same transaction as the audit entry and replay result. For this generation, each removal entry retains the deleted grant counter and its contribution to the membership cursor version. Adding that contribution plus one to the live sum advances the cursor even on deletion. A replacement grant starts above the last removed counter. These checks scan the generation’s audit entries, independently of operation-result retention.

Verification passed with `bash src/Build/verify.sh` (45 registered HTTP operations), OpenAPI validation, five serial Chromium fixtures and `python3 src/Build/test-apple-containers.py` on Apple container 1.2.0 using the recorded stack. Linux ARM64 image `sha256:b9e48c78407fb43fc7d898afbaaefba34c702e5fd8e851b061ec2a74b2b3c9a5` passed isolation and restart checks. The isolated HTTP proof covers denial, immediate loss of access, rejoining and stale removal. Additional cursor assertions passed on the host with `--invitation-proof`.

### Human account status

Installation Admins can open **Board setup → People → All Accounts** to review people across the installation, including people without board memberships. Match the stable principal ID against Authorized Users. The configured owner has no disable action. Agent identities are managed separately.

**Disable account** denies subsequent authenticated requests on every board. Existing memberships remain. The same SQLite transaction revokes that person’s delegated grants, refresh families and access tokens. **Enable account** restores eligibility for the retained memberships after fresh Google sign-in. New consent is required for delegated access. For a single board, use **Remove member** instead.

- `GET /api/v1/admin/accounts` returns up to 50 human identities per page, with status, owner flag and identity administration revision. A directory change invalidates the cursor. Reload after HTTP 409.
- `POST /api/v1/admin/accounts/status` requires the human Admin cookie, CSRF token, operation context and nonce, principal ID, explicit boolean `enabled` and `expectedAdministration` from the directory. Missing revision returns 428 and stale revision returns 412. The service refuses owner changes and excludes agent identities.
- Google cookies carry the identity revision at sign-in. Cookies issued before this change map to the initial revision. The server checks current status and revision at cookie validation and again for transactional actor checks. Both status transitions advance the revision, so an old session stays invalid after re-enabling.

Verification passed with `bash src/Build/verify.sh` (21 frontend tests, 47 HTTP operations), OpenAPI validation, five serial Chromium fixtures and `python3 src/Build/test-apple-containers.py` with Apple container 1.2.0 and the recorded stack. Linux ARM64 image `sha256:795bd63001fe36878cdf60f70d697f0d0eabfb8acabeb1f470eb1dd6469b5bc5` passed isolation and restart checks. Isolated OIDC and SQLite tests cover owner protection, stale updates, old cookies, re-enabling and selective delegated revocation. No live account was changed.

### Reactivating Codex clients (historical)

For an installation Admin requesting board states with `includeClients=true`, `codexClients` continues to contain only active registrations. The additional `disabledCodexClients` list uses the same public fields and filters for board grant, enabled agent identity, resource and registered callback. Both lists are null for non-Admins and ordinary polling.

**AI Agents → Disabled clients → Enable client** confirms the public client ID and installation-wide effect. The action posts the latest client administration revision to `/api/v1/admin/oauth-clients/status`. It preserves the existing client ID and board role. A stale request requires reloading setup. Revoked connections stay revoked, so login and consent must be repeated.

Verification passed with `bash src/Build/verify.sh` (21 frontend tests, 47 HTTP operations), OpenAPI validation and `python3 src/Build/test-apple-containers.py` on Apple container 1.2.0 with the recorded stack. Linux ARM64 image `sha256:6e76043e9e6d65c1414304dd71ae53b066dcdca7ccbfe9d5ffa70cd7b1c6432a` passed isolation and restart checks. Isolated HTTP tests verify Reader denial, stale revisions and rejected old bearer access. All five serial Chromium fixtures passed, including cancellation and confirmation for two same-name clients at 320 px. No live client was changed.

### Agent identity administration (historical UI)

In **Board setup → AI Agents**, **Board clients** shows this board’s Codex registrations. Expand a registration to find its agent ID. **All agents** lists registered identities across the installation, including those without board grants. Match by full ID before confirming a change. An identity can own several clients.

**Register standalone agent** creates an identity without a client or any board grant. Confirm the name before submitting; the result displays its unique agent ID. Client registration and board access are separate operations. If the response is interrupted, close setup and use **Retry original save** to recover the same operation before creating another identity.

For an enabled agent, **Register client** creates a unique client ID for that identity. Choose a confidential workload client, which issues a secret, or a public OAuth client, which requires one exact callback. The UI does not configure multiple callbacks, dynamic loopback ports or confidential clients with callbacks; use the Admin API for those cases. No board grant is added, but the client can use the agent's existing grants. Review the agent ID, client ID and callback before confirming. Save the secret at issuance; it is not shown in later reads. If a response is interrupted, close setup and retry the original operation before creating another. An expired retry displays the client ID for reconciliation via the Admin client lookup; an expired secret cannot be recovered.

Standalone client verification: `bash src/Build/verify.sh` passed, including SQLite and HTTP proofs for no new grant, non-Admin denial, CSRF, non-cacheable issuance and exact retry. Five serial Playwright 1.58.2 Chromium fixtures passed, including both client types, confirmation cancellation, secret recovery and mismatched-response rejection at 320 px. The focused fixture also checked expired-retry reconciliation. Apple Containers 1.2.0 passed Linux ARM64 proofs, runtime and restart checks on image `sha256:3c59196855b726588cd66637646ef22e78de724c8171cc9ff356077e15cb6178`. No live clients were registered.

Standalone registration verification: `bash src/Build/verify.sh` passed, including SQLite proof of replay without a client or board grant and existing non-Admin denial. Five serial Playwright 1.58.2 Chromium fixtures passed, including confirmation cancellation, creation and interrupted-response retry at 320 px. `python3 src/Build/test-apple-containers.py` passed the Linux ARM64 proofs, runtime and restart checks on image `sha256:1f3450d4f7e187a1e0be963881d161fc4706d3f8a3cc3609d4c653ae2ae2a0f0`. No live identity was created.

Disabling an agent retains board grants and client registrations. It revokes that identity’s delegated grants, access tokens and refresh families. Re-enabling an identity allows valid credentials on enabled clients to be used again. Revoked connections require new consent. A disabled client stays disabled. Use **Revoke client access** to target only one registration.

The human Admin API adds `GET /api/v1/admin/agents`. Each entry contains only ID, name, enabled status and administration revision. Supply `limit` (1–50, default 50) and a URL-encoded `cursor` for later pages. Identity registration or a status change invalidates the cursor with HTTP 409. Human and agent cursors are separate. A non-Admin receives 404. Board settings with client details include the matching `principalId` for active and disabled registrations.

The UI sends the identity revision to `POST /api/v1/admin/agents/status` with the authenticated operation context, nonce and CSRF token. It refreshes the directory and board clients after a status request. Stale changes require review.

Verification passed with `bash src/Build/verify.sh` (21 frontend tests and 48 registered human HTTP operations), OpenAPI validation and `python3 src/Build/test-apple-containers.py` on Apple container 1.2.0 using the recorded stack. Linux ARM64 image `sha256:210de7739cf2d0f83649791c6063d8e68e0b4fb3f8f0d49e55427b581dd6a945` passed isolation and restart checks. The isolated HTTP proofs cover Reader denial, pagination and stale revisions. All five serial Chromium fixtures passed, including selection by identity and client refresh at 320 px. No live agent was modified.

### Confidential client administration (historical UI)

Open **Board setup → AI Agents → Confidential clients** as installation Admin. This view covers every board. Expand a row to see the client ID, agent ID and credential records. A disabled agent blocks access even if its client is enabled. Disabling a client revokes its tokens and delegated connections. Enabling it again allows use of valid credentials if the agent is enabled.

To issue a replacement for an enabled client and agent, select **Rotate credential** and confirm the client ID. Existing credentials remain valid until revoked. The resulting dialog initially hides the secret; show or copy it and save it securely before closing. If clipboard access fails, select and copy it manually. An interrupted response can be recovered with **Retry original save** while its operation context remains valid. After expiry, the secret cannot be retrieved; check credential IDs before issuing another.

To retire a credential, confirm that workers have switched to the replacement. Select **Revoke credential** and verify both IDs in the confirmation. The existing revision-checked command permanently revokes the selected credential and denies access tokens tied to it. Other credentials remain independent.

- `GET /api/v1/admin/confidential-clients` returns client ID, name, agent ID, both enabled flags and the client administration revision.
- `GET /api/v1/admin/credentials?clientId=…` returns credential ID, client ID, revocation flag and credential administration revision. A public or unknown client has no credential entries.
- Both reads require direct human Admin authorization, disallow caching and accept an optional URL-encoded cursor and a limit of 1–50. Neither query selects the credential hash. A changed directory or credential set invalidates pagination with HTTP 409. The UI uses the matching client or credential revision on writes.

Rotation verification: `bash src/Build/verify.sh` and `python3 src/Build/test-apple-containers.py` passed with the recorded stack. The HTTP proof covers CSRF, a non-cacheable issuance, replay and stale revisions. Five serial Playwright 1.58.2 Chromium fixtures passed, including rotation confirmation, hidden secret, denied clipboard, dismissal and lost-response retry at 320 px. No live credentials were changed.

Verification passed with `bash src/Build/verify.sh` (21 frontend tests and 50 registered HTTP operations), OpenAPI validation, five serial Chromium fixtures and `python3 src/Build/test-apple-containers.py` using Apple container 1.2.0 and the recorded stack. Linux ARM64 image `sha256:353bf728effe04099cc8f6c840d714e4344ff3e53cf611b2a4edd6b159e2f6f1` passed isolation and restart checks. The isolated HTTP suite verified Reader denial, metadata-only responses, stale credential cursors and independent replacement credentials. The 320 px touch fixture exercised cancellation, revocation and client disablement. No live credentials were changed.
