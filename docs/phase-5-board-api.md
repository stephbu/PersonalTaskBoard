# Phase 5 — Board API and touch UI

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

The board's Setup button now opens an in-page state editor, including while New card is visible; it preserves the create-card title and destination. The former link led to installation bootstrap and its success page had no path back. That bootstrap page now includes an Open board link.

Human Contributors and installation Administrators can add freely named intermediate states and rename existing intermediate states. Ready and Done retain their protected roles. Names are bounded to 200 characters, normalized, nonblank and unique within the board without case distinctions; boards support at most 200 states. Tags remain independent. State identity, card revisions and claims survive renames.

Human-authenticated endpoints: `GET /api/v1/boards/{id}/states`, `POST /api/v1/states`, `POST /api/v1/states/rename`. Writes require CSRF, the existing operation envelope/nonce, and expected board administration revision for creation or state administration revision for rename. Atomic writes advance the relevant administration revisions and append history. Readers and agents cannot organize states. Existing selected access lists are not broadened. State removal and custom ordering remain pending.

Browser regression procedure: open New card, enter an unsaved title, open Board setup, type a new state, save it, rename that state, and check the unsaved title and destination remain. Refresh while setup is open and verify exactly one setup panel remains with its input intact. The first browser run found colliding sibling React keys for setup/search; these now use distinct prefixes.

Verified state-setup checkpoint: full local verification passed with 76 human-auth/query checks, 171 OAuth/MCP checks, 39 search checks, 15 administrator-principal checks and 12 state checks, plus prior domain/storage proofs. Final Linux build passed the same suite. The repository Apple runtime runner passed frontend/HTTP, non-root/read-only/capability/resource-limit and stop/start checks; the HTTPS demo checks passed after recreation. Final demo manifest: `sha256:0d690e04c30c9f97ce4e99076e95ed720854484b587e837adada8ca9ee6ed179`.

Real Google browser verification on the demo: opened New card, typed an unsaved title, opened Board setup, created “Waiting for review,” renamed it to “Review,” and refreshed. The board/state selector reflected both writes; the title remained unchanged and exactly one setup panel remained. The disposable card draft was canceled without creating a card; Review remains in the demo. A local runtime interruption required restarting Apple Containers and signing in again; no auth boundary was bypassed.
