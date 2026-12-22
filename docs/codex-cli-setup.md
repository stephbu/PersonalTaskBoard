# Codex CLI local setup

## Connect AI Agent

1. Sign in as the installation Admin. Open your board and choose **Board setup → AI Agents → Connect AI Agent**.
2. Enter a name and select Reader or Contributor. Verify the board and loopback callback before choosing **Register agent**. Reader is the default.
3. Copy the generated block to your local `~/.codex/config.toml`. It contains a public client ID and no credentials. A URL-only entry attempts unsupported dynamic registration with CLI 0.153.0. If replacing one, remove just that obsolete entry to avoid duplicate servers.
4. Run the displayed login command. Select the intended board and permission in the consent screen. Contributor writes require **Contribute** here too.
5. Start a fresh Codex session. Verify `contract_info`, `boards_list` and `columns_list` before writing.

To recover the configuration, expand its row under **Codex registrations**. Each row shows the name, board role and last eight characters of the public client ID. Use **Connect AI Agent** again to add another registration. **Revoke client access** disables that client across all boards and revokes its tokens. Other registrations are independent.

To reuse the same public ID, open **Disabled clients** in **AI Agents**. Verify the full ID and board role, select **Enable client** and confirm the installation-wide change. Copy the login command from the reopened registration and complete a new consent. Old tokens stay revoked. Only registrations with an enabled agent identity and a grant on this board appear here.

## Manual registration for the local proof

Phase 4 is pre-release. See [implementation evidence and refresh gate](phase-4-oauth-mcp.md). Use a clean schema-4 installation for this proof; preserve the older installation rather than upgrading its database directly.

1. Configure real Google sign-in, the explicit owner and trusted localhost HTTPS using [Phase 3 setup](google-local-setup.md). Keep private configuration, credentials, keys and state under ignored `data/`, outside the container build context. Start the chosen private configuration with `bash src/Build/run-local-google.sh /absolute/path/to/private-settings.json`.
2. Sign in as the configured human Admin. Create/open the initial board at `https://localhost:7443/setup`. At `/setup/agent`, register a separate public agent client, select one board and Reader or Contributor, and register the exact callback `http://127.0.0.1:7444/callback`. Leave workload credential unchecked for browser OAuth. The agent does not inherit installation Admin rights. Other boards require explicit grants and consent.
3. Add the following to your local Codex configuration (not the repository). Replace the client ID with the registered ID. Retain normal interactive tool approval defaults for ordinary use.

```toml
[mcp_servers.personal_task_board]
url = "https://localhost:7443/mcp/v2"

[mcp_servers.personal_task_board.oauth]
client_id = "<registered-public-client-id>"
callback_url = "http://127.0.0.1:7444/callback"
callback_port = 7444
```

4. For Reader, run `codex mcp login personal_task_board --scopes kanban.read`. For Contributor, run `codex mcp login personal_task_board --scopes kanban.read,kanban.write`. Open the printed authorization URL; review the explicit board/role and renewal wording before approving. Codex stores OAuth credentials in its normal local credential store. Never paste tokens into configuration, chat or Git. Do not redundantly set `oauth_resource` for this CLI version: protected-resource discovery already supplies it; the duplicate resource parameter is rejected.
5. Ask Codex to read `contract_info`, `boards_list` and `columns_list`. For Contributor testing only, start a named worker through `operation_context` and `session_start`; retain the returned handle. Two worker names share OAuth credentials but retain separate session/claim ownership. Generate operation nonces as 32 ASCII hexadecimal characters (a UUID without hyphens). Reuse an operation's original context, nonce and inputs only for an exact retry inside its issued window. Read current opaque revisions before edits; reconcile conflicts deliberately. Handles and revisions are not authentication.

For noninteractive **isolated acceptance testing only**, a transient server configuration may set `default_tools_approval_mode="approve"` for this one proof server. This allows the already-authorized tool writes under `codex exec`'s otherwise noninteractive policy; it does not grant server permissions or relax the filesystem sandbox. Do not change global approval defaults for the proof.

Production now advertises refresh after the completed CLI proof and explicit operator approval. New consent discloses the configured 30-day inactivity window; earlier short-lived consent is not upgraded. The test-assembly-only CLI compatibility host explicitly injects the verified rotation profile and one-minute access lifetime into separate `phase4-*` state while retaining real Google sign-in. Lost committed refresh responses can require reauthorization: replay defense revokes that connection family. Do not weaken TLS validation or copy credentials between stores to work around a failed connection.
