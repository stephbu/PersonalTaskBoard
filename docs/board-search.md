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

The UI polls visible-tab results every five seconds, retains the number of loaded matches, rejects stale in-flight results and preserves editor drafts. It labels the number **shown**, not a fictitious complete count. Load more and manual refresh use the same query. Request failures remain visible. Done inactivity defaults to 24 hours in both search and column pages. Column pages expose the authorized inactive count and include-hidden option.

Verification includes real SQLite matches beyond the initial 50 cards, Unicode/literal punctuation, category intersections, quoted values, actual-claim assignment, restricted columns, unique multi-page traversal, mutation/expiry invalidation and unchanged history/inactivity on reads. Shared HTTP/MCP and real-browser search/draft checks also passed; final counts/image are recorded after full verification.

System settings → Behavior lets human Admins edit the global default; Board setup → Behavior lets human Contributors and Admins edit a board override. Each can set hours, explicitly disable hiding, or reset to inherit. The effective value and its source are shown. Changes are revision-checked, audited and support exact retries. Values must be finite, positive and no more than 87600 hours.

Operator configuration (private settings, not Git): `Visibility.InactiveHours` defaults to 24; JSON null disables hiding. `Visibility.BoardHours` maps stable board IDs to an hour value or null. Precedence is an explicit board value/disable, an operator board override if the board setting has never been saved, a global value/disable, then the operator default. Resetting a board to inherit suppresses its operator override and follows the effective global default. Resetting the global default uses the operator default. Hidden cards remain directly readable when authorized; actual content/tag/state/priority changes reset inactivity, while polling, searching and time alone do not.

State terminology: a column represents a user-defined card state. `Doing` is only the initial editable intermediate state name; it is not a tag or a mandatory stage. `state:` matches actual board-defined names, including quoted names such as `state:"Waiting for review"`. Board setup supports adding comma-separated states, renaming and removing intermediate states. Manual reordering remains pending.

Search keeps the current board columns visible. Column counts reflect loaded matches. The **More** button beside the search box loads additional matches across the board. Search results appear in a blue information notification at the bottom for five seconds. Tap it to dismiss it sooner. Clearing the filter dismisses it immediately. Routine polls do not repeat the count. The clear button appears at the right edge of a nonempty search box and returns focus to the input. Manual refresh and polling update the filter using the same inactive Done setting as the board.

## Concurrent changes during filtering

When a search continuation returns HTTP 409, the browser discards partial results and starts once from the first page with the same filter and requested depth. It announces refreshed matches. Another conflict stops that read and asks the user to refresh. First-page failures, access denials, cancellation and service errors do not trigger this retry.

`node --test src/Tests/Web/*.test.mjs` passed seven tests and `npm --prefix src/Kanban.Web run build` passed. Synthetic Chromium checks verified 100 distinct refreshed results in order, then a separate repeated-conflict case with no partial results or third attempt.

While a search is running, board polls skip starting another search. Changing the query, board, Done visibility or requested depth still cancels the prior read. Chromium with a controlled clock held a continuation across a five-second board poll. The original search completed with 100 results. A separate run changed the query before releasing the old response and retained only the new query's 50 results.

Host verification (`bash src/Build/verify.sh`) and Apple container 1.2.0 (`python3 src/Build/test-apple-containers.py`) passed, including Linux ARM64 isolation and restart on image `sha256:edd65eab7d91fc80bf2b1edba177c3f9c3d202c84c8b73abb7fb58628ba72766`.

Timed notification checks in Chromium at 1440 and 360 CSS pixels wide verified timeout, manual dismissal, no repeat on polling, zero matches, clearing and pagination after dismissal. The board stayed in place. The frontend build and nine Node tests passed.

Keyboard focus pauses the five-second timeout. Keyboard dismissal returns focus to the search field. In Chromium, Shift+Tab from the board picker reached the notification and it stayed available across six seconds and a poll. Enter restored focus to search. A dismissed 503 stayed quiet during a poll and appeared again when a manual refresh failed. Desktop and phone-width tests also passed after review.
