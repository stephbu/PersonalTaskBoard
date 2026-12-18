# Unified board search

The board screen has one **300 ms debounced** search/filter box. Filtering runs over the complete currently permitted board, before pagination; it does not search just loaded cards. Search is read-only and keeps the selected editor/draft separate.

Examples:

- `release` — literal, case-insensitive substring in title, description, routing tags or state name.
- `tag:bug state:Doing` — exact routing tag and exact state name.
- `assignedto:"Codex CLI"` — actual live worker display name, normalized worker name, registered principal label or principal ID.
- `tag:"UI,UX" state:Doing` — punctuation remains part of a tag.
- `state:Done` — explicitly includes that state; fresh Done remains visible by default; inactive Done is included when explicitly requested.

Prefix names are case-insensitive. Quote values containing spaces; within quotes, `\"` and `\\` escape quotes and backslashes. Repeated values within a prefix match any; different prefix categories and remaining plain text intersect. Unknown prefixes remain literal text. There is no `column:` alias: the user-selected term is `state:`. No implicit `assignedto:me`, fuzzy assignment or routing-tag ownership inference is provided.

`GET /api/v1/boards/{id}/search` accepts `q`, repeated exact `tag` and stable-ID `column` filters, `includeDone`, `limit` (default 50, max 200) and `cursor`. Human Google authentication and current column permissions apply. The equivalent read-only MCP tool is `cards_search`, with explicit `boardId`, `text`, `tags`, `columnIds`, `includeDone`, `limit` and `cursor`. Both adapters call `BoardSearch`.

Results follow Ready, intermediate and Done display groups, then stable column ID and card priority/ID. The initial structural UI uses this same order; configurable intermediate-column ordering remains separate Phase 5 work. Deleted cards are excluded. Text uses Unicode ordinal case-insensitive literal matching, not SQLite's ASCII-only LIKE or wildcard expansion.

Cursors bind generation, normalized query, principal, permitted selected columns and a board-history watermark. Content, tags, ranking, claims and grants cannot silently change a traversal: the client gets a stale cursor and must reconcile. Assigned searches also bind an expiry deadline so a lease expiring between pages requires reconciliation without inventing a mutation. This is deliberately conservative: an unrelated event on the same board may invalidate a traversal.

The UI polls visible-tab results every five seconds, retains the number of loaded matches, rejects stale in-flight results and preserves editor drafts. It labels the number **shown**, not a fictitious complete count. Load more and manual refresh use the same query. Request failures remain visible. Done inactivity defaults to 24 hours in both search and column pages. Column pages expose the authorized inactive count and include-hidden option; full settings administration remains pending.

Verification includes real SQLite matches beyond the initial 50 cards, Unicode/literal punctuation, category intersections, quoted values, actual-claim assignment, restricted columns, unique multi-page traversal, mutation/expiry invalidation and unchanged history/inactivity on reads. Shared HTTP/MCP and real-browser search/draft checks also passed; final counts/image are recorded after full verification.

Operator configuration (private settings, not Git): `Visibility.InactiveHours` defaults to 24; JSON null disables hiding. `Visibility.BoardHours` maps stable board IDs to an hour value or null to override/disable the default. Values must be finite, positive and no more than 87600 hours. The full human settings UI remains Phase 5 work. Hidden cards remain directly readable when authorized; actual content/tag/state/priority changes reset inactivity, while polling, searching and time alone do not.

State terminology: a column represents a user-defined card state. `Doing` is only the initial editable intermediate state name; it is not a tag or a mandatory stage. `state:` matches actual board-defined names, including quoted names such as `state:"Waiting for review"`. Board setup supports adding comma-separated states, renaming and removing intermediate states. Manual reordering remains pending.

Search keeps the current board columns visible. Column counts reflect loaded matches and the board-wide Load more matches control extends the filtered page. The clear button appears at the right edge of a nonempty search box and returns focus to the input. Manual refresh and polling update the filter using the same inactive Done setting as the board.
