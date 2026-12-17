# Phase 5 — Board API and touch UI

In progress after the reviewed Phase 4 checkpoint `fae9a50`. Phase 4 production refresh remains gated; this work does not enable it.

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

The complete touch acceptance matrix, conflict/lost-response browser fault injection, narrow-screen/on-screen-keyboard checks, actual claim ownership display, drag-free move/rank controls, search/filter/inactivity, administration and opaque HTTP revision contracts remain pending. This screen is an implementation slice, not completion of Phase 5.

Reviewed screen verification: TypeScript/Vite production build passed; host verification passed 71 human-auth/query checks and 112 Phase 4 checks alongside prior domain/SQLite/worker proofs. The final Apple Containers build passed the same proofs plus effective UID/capability/read-only/resource-limit/HTTP/restart checks. Final screen image: `sha256:9b0f04349e0146ea2aa599586191304571f1643769ac423e6a8c5d415892a9a7`. Both standards/security and specification follow-up reviews cleared all reported findings. The narrow-screen and browser fault-injection limitations above remain explicit.
