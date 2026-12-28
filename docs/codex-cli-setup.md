# Codex CLI local setup

## Connect AI Agent

1. Sign in and choose **System settings → My agents → Connect AI Agent**.
2. Choose Codex CLI, enter a name and select boards and roles, up to your own current access. Reader is the default. Review the selection and authorize the agent.
3. Copy the generated block to your local `~/.codex/config.toml`. It contains a public client ID and no credentials. A URL-only entry attempts unsupported dynamic registration with CLI 0.153.0. If replacing one, remove just that obsolete entry to avoid duplicate servers.
4. Run the displayed login command and sign in as the configuring user. The selected boards and roles are authorized during setup; there is no separate consent screen. Contributor writes also require the client to request `kanban.write`.
5. Start a fresh Codex session. Verify `contract_info`, `boards_list` and `columns_list` before writing.

To recover the configuration, expand its row under **My agents**. **Revoke client access** disables that client across all boards and revokes its tokens. Other registrations are independent.

To reuse the same public ID, select **Enable client** on its disabled row and sign in again. Old tokens stay revoked. **Edit board access** changes an agent's boards and roles; a change revokes existing connections, so sign in again.

The former `/setup/agent` registration and interactive consent workflow is no longer supported. Existing legacy interactive connections stop working; create a private agent and sign in again. Admin-provisioned confidential service accounts remain supported separately.

The [Phase 4 evidence](phase-4-oauth-mcp.md) is historical. Current builds require a fresh schema-5 installation; preserve existing schema-4 data rather than upgrading it directly. Lost committed refresh responses can require reauthorization: replay defense revokes that connection family. Do not weaken TLS validation or copy credentials between stores to work around a failed connection.
