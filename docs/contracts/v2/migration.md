# Worker application contract 2

Historical migration guidance: MCP v2 is retired. See the [v3 migration](../v3/migration.md) for current routes and permissions.

The implemented pre-release worker adapter uses `/mcp/v2` and the exact resource `https://localhost:7443/mcp/v2`. The OAuth issuer remains `https://localhost:7443`; protected-resource metadata lives at `/.well-known/oauth-protected-resource/mcp/v2`.

The frozen Phase 0 v1 draft remains in `contracts/v1` and `baseline-v1`. Its MCP registration was never live. `/mcp` has not been redirected, reinterpreted or retired as v2. This is an explicit new registration/resource, not a silent semantic change at the v1 URL. Future published major contracts must coexist until an explicit client migration/retirement decision.

The important draft-to-implementation correction is the required `sessionHandle` on `card_tags` and `card_rank`. A shared authenticated principal cannot identify which named worker issued a mutation; these commands therefore need the same explicit original-worker binding as other processing mutations. Contract 2 also adds the implemented query/create/edit tools. Human-only administration, recovery, override, settings, snapshots and unclaimed movement remain absent from the registry.

`contract_info` returns application version 2 and the canonical JSON schema SHA-256 digest. SDK serverInfo uses version `2.0.0`, and tool/list results carry `_meta["com.personaltaskboard/application-contract"] = "2"`. Application version is distinct from MCP protocol negotiation, the `/api/v1` human adapter and SQLite schema version.

The schema in `mcp.json` is exported from an authenticated official SDK client/server integration proof, not independently hand-maintained. Regenerate deliberately with `PTB_TOOL_SCHEMA_EXPORT` pointing at that file during the focused OAuth proof, then update the embedded digest in `ContractManifest.cs`. The contract checker verifies the route, bot-only allowlist, explicit worker handles, finish predicates and digest. Freeze the final published baseline only after the real client milestone closes.

Use the explicit new resource/endpoint in client registration and configuration. Existing drafts are reference artifacts, not evidence that a v1 service or client migration has already been deployed.

Additive Phase 5 query: `cards_search` shares the authorized board-search service with HTTP. Optional text accepts the bounded tag:/state:/assignedto: prefix grammar; existing tools and required arguments are unchanged. The SDK-exported schema and embedded digest were regenerated.
