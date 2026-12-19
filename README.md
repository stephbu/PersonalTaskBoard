# PersonalTaskBoard

A self-hosted Kanban board for people and software agents. Organize cards by state, set priorities by touch, and see which worker has claimed a task. Each installation runs one ASP.NET Core service backed by SQLite.

![Trail guide launch board with cards in Ready, Writing, Field check, Review and Done](docs/images/board.png)

*Screenshot of the built web app with fictional sample cards. New boards start empty.*

## Key features

- **Web UI** — Organize cards in custom states, filter the board in place, and adjust priorities with a mouse, keyboard or touch.
- **[HTTP API](docs/phase-5-board-api.md)** — Read boards and update cards through `/api/v1`. Revision checks protect concurrent edits.
- **[MCP server](docs/phase-4-oauth-mcp.md)** — Connect Codex or another MCP client to `/mcp/v2`. Grant board-specific access so agents can find work, claim cards and finish tasks.

## Use the board

- **Create a card** with **+** in Ready. Enter a title, description, state and optional routing tags, one per line.
- **Open a card** to edit it, move it, change priority or inspect its dated history. Active claims protect the card’s content and state.
- **Reorder cards** by dragging onto the upper or lower half of another card in the same column. Clear the filter first. On touch or keyboard, open the card and use the priority arrows. Change state separately in card details.
- **Filter in place** with plain text or prefixes such as `tag:maps`, `state:"Field check"` and `assignedto:"Quality-1"`. Combine filters to narrow the board. Clear the field with **×**.
- **Customize the workflow** under the setup cog. Add intermediate states in one batch, for example `Writing, Field check, Review`. Edit a name and select the checkmark to save it.
- **Set auto-refresh** in Board setup. Choose 5, 10, 30 or 60 seconds on this device. Refresh pauses while the tab is hidden or offline.
- **Manage boards** as an installation administrator. Choose **＋ New board…** in the picker or rename the current board in Setup.
- **Copy a board link** or display its QR code under **Board setup → Board link and QR code**. The URL survives renames. Recipients need board access. A localhost link opens only on the machine hosting the demo.
- **Connect Codex** under **Board setup → Connect AI Agent** as an installation administrator. Follow the [Codex setup guide](docs/codex-cli-setup.md) for registration, consent and revocation.

## Run locally on Windows

Follow the [Windows, WSL2 and WSLC guide](docs/windows-wslc.md) for the Linux checkout, pinned image build, disposable container check and authenticated development server. Windows runtime acceptance is pending.

## Run locally on macOS

Use a Git client with SHA-256 repository support. The build requires Python 3.12+, Node.js 24.3+ with npm, curl and a working TLS trust store. The demo uses Apple Containers on Apple silicon.

1. From the repository root, run `bash src/Build/build.sh`. This resolves the supported .NET LTS stack, installs a local SDK and runs verification.
2. Follow [Google sign-in and local HTTPS setup](docs/google-local-setup.md). Register the web client with the exact callback `https://localhost:7443/signin-google`. Set the administrator principal in private configuration. Keep credentials, keys and local settings out of Git.
3. Start Apple Containers and run `python3 src/Build/demo.py up`. Open [the local board](https://localhost:7443/) and complete owner setup. See the [demo guide](docs/local-demo.md) for first sign-in, restart and volume management.

For subsequent checks with the recorded stack, run `bash src/Build/verify.sh`. After building the frontend, run `python3 src/Build/test-apple-containers.py` for Linux ARM64 verification.

## Architecture and status

The React and TypeScript frontend uses a Google-authenticated HTTP API. Agents connect to `/mcp/v2` using OAuth and explicit board grants. A worker can claim, renew, release and finish work. Human and agent requests use shared application policies.

Phase 5 is in progress. The project is still under development. Review the [implementation plan](docs/implementation-plan.md) and [operations guide](docs/operations.md) before deploying.

[Specification](docs/spec.md) · [Build and verification](docs/build-and-verification.md) · [Search syntax](docs/board-search.md) · [OAuth](docs/oauth-contract.md) · [MCP tool schema](docs/contracts/v2/mcp.json) · [Storage layout](docs/container-disk-layout.md)
