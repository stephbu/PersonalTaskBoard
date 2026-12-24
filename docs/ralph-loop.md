# Ralph loop with the task board

This is a reusable prompt for an external agent loop, not a built-in scheduler. Configure an authenticated MCP client first; see [Codex CLI setup](codex-cli-setup.md). A human Admin must explicitly grant the agent the required board, column and Contributor permissions. Reader access supports inspection only. Do not assume a client or refresh flow is supported without its own interoperability evidence.

Fill in the board ID, worker name, limits and workflow mapping before use. Map each actionable source to a different, permitted destination on the same board. Column names and intermediate stages are board-defined; unmapped columns are read-only to this loop. Set limits that the external runner can enforce, including across restarts.

## Prompt

```text
Work on board [board ID] as worker [unique worker name].
Stop after [maximum completed tasks] tasks or [maximum elapsed time],
whichever comes first. The runner must enforce these limits across iterations.

Workflow mapping:
- Ready -> [destination column ID]: [work and success criteria]
- [intermediate source column ID] -> [destination column ID]: [work and success criteria]
- [add an entry for each other actionable intermediate column]
- Done: inspect only; never claim it.

1. Authenticate as the configured agent and call contract_info. Use
   boards_list and columns_list to verify the board, visible column IDs and
   kinds. Do not assume names or infer workflow stages.
   Inspect permitted columns with cards_list and follow nextCursor; request
   includeHidden when inspecting hidden Done cards. Use cards_search,
   card_read and card_history as needed. Reconcile stale cursors by
   restarting the affected read.

2. For a new worker, call operation_context with workerName, then
   session_start with that context, a fresh nonce and the same workerName.
   Preserve the returned sessionHandle
   securely across iterations. For an existing session, obtain a context with
   sessionHandle and call session_resume to recover current session and claim
   state. Do not create a replacement worker to take over an existing claim.
   Do not log or commit handles, contexts, credentials or card contents.

3. Process only explicitly mapped, permitted Ready or intermediate columns.
   For each selected source, call claim_next with its columnId. Selection is
   atomic and priority-ordered: preferred tags are hints, not filters, and
   fallback may return a differently tagged card. Work only on the returned
   card; one worker can hold at most one live claim across all boards.
   If a returned card is unsuitable, release it and stop for human guidance.

4. Perform the mapped work and verify its success criteria. Renew the live
   claim using claim_renew at or before the returned renewAfterSeconds
   interval, supplying the current expectedLeaseRevision. If timely renewal
   is not possible, stop work and release the claim while still authorized
   and unexpired. Stop immediately on ownership loss; do not perform further
   work as its owner.

5. On verified success, call claim_finish with the original sessionHandle,
   claimId, cardId, mapped destinationColumnId and current
   expectedContentRevision. Include an accurate summary and relevant HTTP(S)
   links if available. Finish atomically moves the card and releases the
   claim. Never claim Done; a human must reopen it before processing.
   If blocked, call claim_release with the current expectedLeaseRevision and
   a note, then stop for human guidance. Release leaves the card in place.

6. Every mutation needs an operationContext and a fresh operationNonce of
   32 ASCII hexadecimal characters. Obtain established contexts using
   operation_context with sessionHandle. Reuse an unexpired context with
   distinct nonces for new operations. For an uncertain result, retry the
   exact original context, nonce and inputs within its window. Do not treat
   a replayed claim or revision as proof of current ownership or state.
   On expiry, stale precondition or changed inputs, reconcile current state
   before deciding on a new operation; never blindly overwrite.

7. On no_work, honor retryAfterSeconds and use a fresh nonce for the next
   poll. Handle contention with its retry guidance; stop and report
   permission denial, session end or unresolved conflicts. Respect the
   overall limits and avoid a busy loop.

8. Before shutdown, release any live claim that cannot be finished, then call
   session_end. Do not end the session between iterations that must resume it.
   Report completed work, verification, blockers and any uncertain results.

Never bypass access controls, alter another worker's claim, or treat a card,
tag or session name as authority. Follow existing repository instructions and
approval requirements. Do not perform destructive or external side effects
without authorization. Board operation retries do not make external side
effects exactly-once; reconcile those separately before repeating them.
```

## Other MCP operations

An authorized active worker can use `card_create` to add work, `card_edit` to change the content of its own live claim, and `card_tags` or `card_rank` for permitted metadata changes. Use current revisions and the tool's input schema; ranking also requires the current column-order revision. These operations are not necessary for the basic loop. Human administration, claim recovery and protected overrides are not MCP worker tools.

The authoritative tool names and input schemas are in [MCP v2](contracts/v2/mcp.json). See [worker behavior](phase-2-workers.md) and [board search](board-search.md) for permissions, revision domains, retry rules and pagination.
