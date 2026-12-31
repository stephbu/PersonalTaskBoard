# PersonalTaskBoard

A self-hosted Kanban board for people and software agents. Plan work in the browser, integrate with the HTTP API, or let an AI agent claim and finish tasks through MCP.

## Key features

- **Web UI** — Organize cards in custom states, filter the board in place, and adjust priorities with a mouse, keyboard or touch.
- **[HTTP API](docs/contracts/human-v2.openapi.json)** — Read boards and update cards through `/api/v2`. Revision checks protect concurrent edits.
- **[MCP server](docs/contracts/v3/mcp.json)** — Connect Copilot CLI, VS Code or Codex to `/mcp/v3`. Grant board-specific roles so agents can find work, claim cards and finish tasks.

## Use the board

Each task is a card. Columns show its state, and cards higher in a column have higher priority. The screenshots use fictional data rendered in the current app; new boards start empty.

![Trail guide launch board with cards in Ready, Writing, Field check, Review and Done](docs/images/board.png)

### Create a task

Select **+** in **Ready**. Give the card a title, add an optional description and enter each routing tag on a separate line. Choose the starting state and select **Create card**.

![New card dialog for Map the water stops, with a description, MAPS and FIELD tags, and Ready selected](docs/images/create-card.png)

### Edit a task

Edit the title, description and routing tags together, then select **Save changes** at the bottom right. To move a card, save your edits first, choose a destination and select **Move**.

On touch or keyboard, use **Move** to change state and the priority arrows to reorder a card.

![Card details with an edited title, priority controls and Save changes](docs/images/edit-card.png)

Readers can open **Card details → History** to see worker summaries and reference links under **Work finished**. Contributors can still change tags and priority while a worker has a claim. Content and state stay locked during the claim or while ownership is unknown.

A human installation Admin can choose **Recover claim…** to release work in place, or **Override claim…** to end the claim and save edits together. Both require a reason recorded in history. Recovery preserves priority and leaves the card available for another worker. The [HTTP v2 contract](docs/contracts/human-v2.openapi.json) describes the recovery API.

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
- **Manage accounts** under **System settings → Users → All Accounts** as an installation administrator. Disabling an account ends its access across boards and revokes delegated connections.
- **Manage human access** under **System settings → Users → Authorized Users** as an installation administrator. Reader or Contributor applies to every current and future state on that board. **Remove member** ends board access; cancel outstanding invitations separately.
- **Invite a person** under **System settings → Users → Invites**. Enter their verified Google email, choose Reader or Contributor and share the single-use link privately. No email is sent. **Pending Responses** lets you copy or cancel a link.

System settings uses compact icon controls. Choose **Show action labels** in its header to display text labels; this shares the board toolbar's device preference. Users defaults to the board currently open, and its Board selector lets you manage another board explicitly.

![Board setup showing editable intermediate states and reorder handles](docs/images/states.png)

![System settings showing board-wide Reader and Contributor members](docs/images/members.png)

### Connect and manage AI agents

Open **System settings → My agents → Connect AI Agent**. Choose Codex CLI or Copilot CLI and VS Code, name the agent, and select a Reader or Contributor role for each board. Your agent cannot exceed your own current access. Copy the generated configuration into the client and sign in as the configuring user. See the [Copilot setup guide](docs/copilot-agent-setup.md) or [Codex setup guide](docs/codex-cli-setup.md).

![Connect AI Agent form with Copilot CLI and VS Code and board-wide Reader access selected](docs/images/connect.png)

Expand an agent under **My agents** to copy its configuration, edit board access, revoke the client or delete it. Changing board access revokes its existing connections; sign in again. Installation administrators manage confidential workload clients separately under **System settings → Service accounts**.

MCP uses OAuth with explicitly registered clients. Client ID Metadata Documents (CIMD) and dynamic client registration are not supported; CIMD is planned for assessment in Phase 8. See the [OAuth contract](docs/oauth-contract.md).

![System settings listing private Codex and Copilot agents](docs/images/agents.png)

### Feature gallery

The board link, QR code, client ID and names shown below are examples.

<details>
<summary>Filter cards and move between states</summary>

![Filtering by tag:maps shows matches in their original states](docs/images/filter.png)

![Dragging a card from Ready to the bottom of Writing](docs/images/drag.png)

</details>

<details>
<summary>Review ownership and history, or restore a deleted card</summary>

![A worker claim locks card content and movement](docs/images/ownership.png)

![Card history showing a worker summary and reference link](docs/images/history.png)

![Deleted card selected for restoration to Ready](docs/images/restore.png)

</details>

<details>
<summary>Share a board and choose state colors</summary>

![Board setup showing refresh, board URL and example QR code](docs/images/sharing.png)

![Field check color picker with 25 accents and a No color option](docs/images/colors.png)

</details>

<details>
<summary>Invite a user and review pending invitations</summary>

![Invitation form with a sample email and Reader role](docs/images/invites.png)

![Pending invitation with options to show or cancel the link](docs/images/pending.png)

</details>

<details>
<summary>Copy an agent configuration</summary>

![Private Codex agent with board access and example configuration](docs/images/configuration.png)

</details>

## HTTP API examples

Run these JavaScript snippets in order in the browser console on a signed-in `/boards/{boardId}` page. The browser sends the Google-authenticated app session. Keep cookies and CSRF tokens private. For agent integrations use the [OAuth-protected MCP server](docs/codex-cli-setup.md).

For conditional card and board setup changes, copy the quoted validator into the `If-Match` header. Use the card’s `contentIfMatch` for edits and moves, `metadataIfMatch` for tags and priority, and the board or state’s `administrationIfMatch` for setup. Keep the required JSON revisions. After a 412 response, reload and review the change before trying again.

### Find tasks on the current board

This read-only example uses the same filter syntax as the board. It returns up to 50 matches. Pass the returned `nextCursor` as the `cursor` query parameter to continue with the same filter.

```js
const currentBoard = () => location.pathname.match(/^\/boards\/([a-f0-9]{32})\/?$/i)?.[1];
const boardId = currentBoard();
if (!boardId) throw new Error("Open a board first.");

async function api(path, options) {
  const response = await fetch("/api/v2" + path, options);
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

If a response is lost, retry the same POST with the original header and prepared body within its retry window. Running `prepare` again creates a new operation. On HTTP 412, fetch the card with `await api("/cards/" + card.id)` and review the latest content before preparing another edit. See the [HTTP v2 OpenAPI contract](docs/contracts/human-v2.openapi.json) for more endpoints.

## Run locally on Windows

Follow the [Windows, WSL2 and WSLC guide](docs/windows-wslc.md) for the Linux checkout, pinned image build, disposable container check and authenticated development server. Windows runtime acceptance is pending.

## Run locally on macOS

Use a Git client with SHA-256 repository support. The build requires Python 3.12+, Node.js 24.3+ with npm, curl and a working TLS trust store. The demo uses Apple Containers on Apple silicon.

1. From the repository root, run `bash src/Build/build.sh`. This uses the recorded .NET LTS stack (rechecked weekly, or now with `--refresh`), installs a local SDK and runs verification.
2. Follow [Google sign-in and local HTTPS setup](docs/google-local-setup.md). Register the web client with the exact callback `https://localhost:7443/signin-google`. Set the administrator principal in private configuration. Keep credentials, keys and local settings out of Git.
3. Start Apple Containers and run `python3 src/Build/demo.py up`. The backend builds in a disposable .NET SDK container with [local dependency caches](docs/build-and-verification.md). Open [the local board](https://localhost:7443/) and complete owner setup. See the [demo guide](docs/local-demo.md) for first sign-in, restart and volume management.

For subsequent checks with the recorded stack, run `bash src/Build/verify.sh`. After building the frontend, run `python3 src/Build/test-apple-containers.py` for Linux ARM64 verification.

## Architecture and status

One ASP.NET Core service stores board data in SQLite. The React and TypeScript frontend uses a Google-authenticated HTTP API. Agents connect to `/mcp/v3` using OAuth and explicit board grants. A worker can claim, renew, release and finish work. Human and agent requests use shared application policies.

Phase 5 is awaiting [live acceptance checks](docs/phase-5-acceptance.md) and the newly planned [Phase 5B board-entry/access-request workflow](docs/board-access-requests.md), which is not yet implemented. The project is still under development; backward compatibility is not promised until the owner announces v1-complete. Review the [implementation plan](docs/implementation-plan.md) and [operations guide](docs/operations.md) before deploying.

[Specification](docs/spec.md) · [Build and verification](docs/build-and-verification.md) · [Search syntax](docs/board-search.md) · [OAuth](docs/oauth-contract.md) · [MCP tool schema](docs/contracts/v3/mcp.json) · [Storage layout](docs/container-disk-layout.md)

Task move sounds are an [opt-in prototype](docs/move-sounds.md). Enable the speaker button for the current board; volume and a phrase preview are under Board setup → General.
