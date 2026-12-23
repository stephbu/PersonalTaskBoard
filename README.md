# PersonalTaskBoard

A self-hosted Kanban board for people and software agents. Plan work in the browser, integrate with the HTTP API, or let an AI agent claim and finish tasks through MCP.

## Key features

- **Web UI** — Organize cards in custom states, filter the board in place, and adjust priorities with a mouse, keyboard or touch.
- **[HTTP API](docs/phase-5-board-api.md)** — Read boards and update cards through `/api/v1`. Revision checks protect concurrent edits.
- **[MCP server](docs/phase-4-oauth-mcp.md)** — Connect Codex or another MCP client to `/mcp/v2`. Grant board-specific access so agents can find work, claim cards and finish tasks.

## Use the board

Each task is a card. Columns show its state, and cards higher in a column have higher priority. This example uses a fictional trail guide project. New boards start empty.

![Trail guide launch board with cards in Ready, Writing, Field check, Review and Done](docs/images/board.png)

### Create a task

Select **+** in **Ready**. Give the card a title, add an optional description and enter each routing tag on a separate line. Choose the starting state and select **Create card**.

![New card dialog for Map the water stops, with a description, MAPS and FIELD tags, and Ready selected](docs/images/create-card.png)

### Edit a task

Edit the title, description and routing tags together, then select **Save changes** at the bottom right. To move a card, save your edits first, choose a destination and select **Move**.

On touch or keyboard, use **Move** to change state and the priority arrows to reorder a card.

![Card details with the revised title Map the lake loop water stops and Save changes enabled](docs/images/edit-card.png)

Readers can open **Card details → History** to see worker summaries and reference links under **Work finished**. Contributors can still change tags and priority while a worker has a claim. Content and state stay locked during the claim or while ownership is unknown.

A human installation Admin can choose **Recover claim…** to release work in place, or **Override claim…** to end the claim and save edits together. Both require a reason recorded in history. Recovery preserves priority and leaves the card available for another worker. See the [claim recovery API](docs/phase-5-board-api.md#release-a-claim-without-editing-the-card).

### Organize and share

- **Move between states** by dragging an unclaimed card into another column, including an empty one. The highlighted column shows **Move to bottom**. Clear the filter first.
- **Reorder cards** by dragging onto the upper or lower half of another card in the same column. The highlighted edge marks the insertion point.
- **Filter in place** with plain text or prefixes such as `tag:maps`, `state:"Field check"` and `assignedto:"Quality-1"`. Combine filters to narrow the board. Clear the field with **×**.
- **Customize the workflow** under **Board setup → States**. Add intermediate states in one batch, for example `Writing, Field check, Review`. Edit a name and select the checkmark to save it. Drag the left handle to reorder intermediate states, or tap it for move buttons.
- **Color a column** under **Board setup → States**. Select the dot beside any state, including Ready or Done. Choose one of 25 accents or **No color**. This preference stays in your browser for this account and board.
- **Set auto-refresh** in **Board setup → General**. Choose 5, 10, 30 or 60 seconds on this device. Refresh pauses while the tab is hidden or offline.
- **Manage boards** as an installation administrator. Choose **＋ New board…** in the picker or rename the current board in **Board setup → General**.
- **Restore deleted cards** from the trash icon on the board toolbar if you have permission.
- **Copy a board link** or display its QR code under **Board setup → General → Board link and QR code**. The URL survives renames. Recipients need board access. A localhost link opens only on the machine hosting the demo.
- **Manage accounts** under **Board setup → People → All Accounts**. Disabling a human account ends access across all boards and revokes delegated connections. Re-enabling requires fresh sign-in and new agent consent.
- **Manage human access** under **Board setup → People → Authorized Users** as an installation administrator. Use **Edit state access** to choose visible states. Switch between Reader and Contributor independently. **Remove member** ends board access. Cancel any outstanding invitations separately under **Pending Responses**.
- **Invite a person** under **People → Invites**. Enter their verified Google email, choose Reader or Contributor and share the single-use link privately. **Pending Responses** lets you copy an existing link or cancel it. Localhost links only work on the machine running the demo.
- **Connect Codex** under **Board setup → AI Agents → Connect AI Agent** as an installation administrator. Follow the [Codex setup guide](docs/codex-cli-setup.md) for registration, consent and revocation.

### Manage multiple AI agents

Open **Board setup → AI Agents → Board clients** to see each registration’s board role and the last eight characters of its public client ID. Use the ID to distinguish agents with the same name. Expand a row to copy its configuration and login command. **Revoke client access** disables that client across all boards. To reuse the registration, open **Disabled clients**, choose **Enable client**, then sign in and approve access again.

Use **Confidential clients** to review workload client and agent status across all boards. Expand a client to inspect credential IDs or revoke a specific credential. Revocation is permanent. Check that workers have switched to a replacement first.

Use **All agents** to manage an identity across every board and client. Match its full agent ID against the registration before disabling it. Re-enabling lets valid workload credentials work again. Delegated connections require fresh consent.

![AI Agents showing two Readers and a Contributor with distinct client ID suffixes](docs/images/agents.png)

### Feature gallery

Expand a workflow to see it in the app. The QR code and client IDs below are examples.

<details>
<summary>Filter cards and drag between states</summary>

![Filtering by tag:maps leaves three matches in their original columns](docs/images/filter.png)

![Dragging Plan the sunrise hike from Ready to the bottom of Writing](docs/images/drag.png)

</details>

<details>
<summary>Check ownership, review completed work and restore a deleted task</summary>

![Trail scout holds a claim, locking content and movement while priority remains editable](docs/images/ownership.png)

![Card history includes a worker summary, reference link and earlier claim and creation events](docs/images/history.png)

![Deleted cards with a task selected for restoration to Ready](docs/images/restore.png)

</details>

<details>
<summary>Reorder states and choose column colors</summary>

![States with handles on intermediate rows and color controls beside each name](docs/images/states.png)

![Field check color picker with 25 accents and a No color option](docs/images/colors.png)

</details>

<details>
<summary>Rename and share a board, adjust refresh and manage access</summary>

![General settings showing the board name, refresh interval, board URL and QR code](docs/images/sharing.png)

![Authorized Users showing a board-wide Reader and a Contributor limited to Writing and Field check](docs/images/members.png)

![Invites form with Reader selected for a sample Google account](docs/images/invites.png)

![Pending Responses with recipient, role, expiry, Show link and Cancel invitation](docs/images/pending.png)

</details>

<details>
<summary>Register another Codex agent and copy its configuration</summary>

![Connect AI Agent with Reader selected and the loopback callback visible](docs/images/connect.png)

![Map editor expanded with copyable Codex configuration and Contributor login command](docs/images/configuration.png)

</details>

## HTTP API examples

Run these JavaScript snippets in order in the browser console on a signed-in `/boards/{boardId}` page. The browser sends the Google-authenticated app session. Keep cookies and CSRF tokens private. For agent integrations use the [OAuth-protected MCP server](docs/codex-cli-setup.md).

For [conditional card changes](docs/phase-5-board-api.md#conditional-card-changes) and [board setup changes](docs/phase-5-board-api.md#board-setup-conditional-writes), copy the quoted validator into the `If-Match` header. Use the card’s `contentIfMatch` for edits and moves, `metadataIfMatch` for tags and priority, and the board or state’s `administrationIfMatch` for setup. Keep the required JSON revisions. After a 412 response, reload and review the change before trying again.

### Find tasks on the current board

This read-only example uses the same filter syntax as the board. It returns up to 50 matches. Pass the returned `nextCursor` as the `cursor` query parameter to continue with the same filter.

```js
const currentBoard = () => location.pathname.match(/^\/boards\/([a-f0-9]{32})\/?$/i)?.[1];
const boardId = currentBoard();
if (!boardId) throw new Error("Open a board first.");

async function api(path, options) {
  const response = await fetch("/api/v1" + path, options);
  if (!response.ok) throw new Error(`HTTP ${response.status} on ${path.split("?")[0]}`);
  return response.json();
}

const query = new URLSearchParams({ q: "tag:MAPS", limit: "50" });
const matches = await api(`/boards/${boardId}/search?${query}`);
console.log(matches.cards.length, "matches on this page");
```

### Create a task in Ready

**The next two examples write to the open board.** Use a test board with Contributor access and permission to create cards in Ready. Stay on that board throughout. Each new change needs a fresh operation context and nonce.

```js
const { csrfToken } = await api("/session");
function post(path, body, ifMatch) {
  if (currentBoard() !== boardId) throw new Error("Return to the original test board.");
  return api(path, {
    method: "POST",
    headers: { "Content-Type": "application/json", "X-CSRF-TOKEN": csrfToken,
      ...(ifMatch ? { "If-Match": ifMatch } : {}) },
    body: JSON.stringify(body)
  });
}

async function prepare(fields) {
  const { operationContext } = await post("/operation-contexts", {});
  return { ...fields, operationContext, operationNonce: crypto.randomUUID().replaceAll("-", "") };
}

const { columns } = await api(`/boards/${boardId}/columns`);
const ready = columns.find(column => column.kind === "Ready");
if (!ready) throw new Error("Ready is unavailable on this board.");

const creation = await prepare({
  boardId, columnId: ready.id, title: "Map the water stops",
  description: "Mark both fountains on the lake loop map.",
  tags: ["MAPS", "FIELD"]
});
const created = await post("/cards", creation);
const card = created.data.card;
```

### Edit the task you just created

Send the card's `contentState` unchanged as `expectedContent`. The server checks that revision before applying the edit.

```js
const edit = await prepare({
  cardId: card.id, title: card.title,
  description: "Mark both fountains on the lake loop map. Add the refill station at the north gate.",
  expectedContent: card.contentState
});
const updated = await post("/cards/edit", edit, card.contentIfMatch);
console.log(updated.outcome);
```

If a response is lost, retry the same POST with the original header and prepared body within its retry window. Running `prepare` again creates a new operation. On HTTP 412, fetch the card with `await api("/cards/" + card.id)` and review the latest content before preparing another edit. See the [board API guide](docs/phase-5-board-api.md) and [OpenAPI draft](docs/contracts/human-v1.openapi.json) for more endpoints.

## Run locally on Windows

Follow the [Windows, WSL2 and WSLC guide](docs/windows-wslc.md) for the Linux checkout, pinned image build, disposable container check and authenticated development server. Windows runtime acceptance is pending.

## Run locally on macOS

Use a Git client with SHA-256 repository support. The build requires Python 3.12+, Node.js 24.3+ with npm, curl and a working TLS trust store. The demo uses Apple Containers on Apple silicon.

1. From the repository root, run `bash src/Build/build.sh`. This resolves the supported .NET LTS stack, installs a local SDK and runs verification.
2. Follow [Google sign-in and local HTTPS setup](docs/google-local-setup.md). Register the web client with the exact callback `https://localhost:7443/signin-google`. Set the administrator principal in private configuration. Keep credentials, keys and local settings out of Git.
3. Start Apple Containers and run `python3 src/Build/demo.py up`. The backend builds in a disposable .NET SDK container with [local dependency caches](docs/build-and-verification.md). Open [the local board](https://localhost:7443/) and complete owner setup. See the [demo guide](docs/local-demo.md) for first sign-in, restart and volume management.

For subsequent checks with the recorded stack, run `bash src/Build/verify.sh`. After building the frontend, run `python3 src/Build/test-apple-containers.py` for Linux ARM64 verification.

## Architecture and status

One ASP.NET Core service stores board data in SQLite. The React and TypeScript frontend uses a Google-authenticated HTTP API. Agents connect to `/mcp/v2` using OAuth and explicit board grants. A worker can claim, renew, release and finish work. Human and agent requests use shared application policies.

Phase 5 is in progress. The project is still under development. Review the [implementation plan](docs/implementation-plan.md) and [operations guide](docs/operations.md) before deploying.

[Specification](docs/spec.md) · [Build and verification](docs/build-and-verification.md) · [Search syntax](docs/board-search.md) · [OAuth](docs/oauth-contract.md) · [MCP tool schema](docs/contracts/v2/mcp.json) · [Storage layout](docs/container-disk-layout.md)
