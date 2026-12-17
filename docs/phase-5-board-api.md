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
