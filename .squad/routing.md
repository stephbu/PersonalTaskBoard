# Work Routing

How to decide who handles what.

## Routing Table

| Work Type | Route To | Examples |
|-----------|----------|----------|
| Architecture, priorities and cross-domain review | Lead | Phase boundaries, integration decisions, triage |
| APIs, SQLite, worker lifecycle and snapshots | Backend | Claims, transactions, migrations, sanitized exports |
| React, accessibility, touch and board workflows | Frontend | Board entry, keyboard support, access requests |
| Identity, OAuth, permissions and threat review | Security | Google sign-in, MCP grants, board authorization |
| Automated suites, interoperability and acceptance | Tester | Shared suite registry, browser and client evidence |
| Containers, operations and cloud deployment | Infra | Runtime isolation, durable storage, Azure planning |
| Human interaction review and charter proposals | Improvement | Generalizable charter gaps or no actionable change |

Scribe, Ralph, Rai and Fact Checker retain their built-in support roles and
triggers; they are not specialist casting entries. @copilot retains its
capability profile and disabled auto-assignment in `team.md`.

## Human interaction review

For each human message delivered to an active Squad coordinator, request an
Improvement review during that turn when the host and current permissions allow
dispatch. Give Improvement only a minimal, sanitized observation of the
interaction and the relevant charter, not the raw message or transcript. Omit
names, identifiers, credentials, card content and other sensitive or personal
data; if even a sanitized observation would expose sensitive information, skip
it. Wait for the review before the final response where the host permits, and
surface a concise actionable proposal, or nothing if none is warranted.

Proposals identify the charter, suggested change and generalizable reason. Ask
for explicit human approval before editing a charter; a proposal or silence is
not approval. Do not write raw interactions or unapproved proposals to logs,
history, memory or decision files. Any later approved changes follow the
configured state-backend and decision practices.

This is a coordinator instruction, not a platform hook or scheduler. It applies
only while Squad is active and can see the message; it cannot observe other
sessions or guarantee dispatch. If dispatch or safe review is unavailable,
report that review was not performed rather than claiming it happened. The
human may request a manual review of an interaction visible in the session.

## Issue Routing

| Label | Action | Who |
|-------|--------|-----|
| `squad` | Triage: analyze issue, assign `squad:{member}` label | Lead |
| `squad:{name}` | Pick up issue and complete the work | Named member |

### How Issue Assignment Works

1. When a GitHub issue gets the `squad` label, the **Lead** triages it — analyzing content, assigning the right `squad:{member}` label, and commenting with triage notes.
2. When a `squad:{member}` label is applied, that member picks up the issue in their next session.
3. Members can reassign by removing their label and adding another member's label.
4. The `squad` label is the "inbox" — untriaged issues waiting for Lead review.

## Rules

1. **Eager by default** — spawn all agents who could usefully start work, including anticipatory downstream work.
2. **Scribe always runs** after substantial work, always as `mode: "background"`. Never blocks.
3. **Quick facts → coordinator answers directly.** Don't spawn an agent for "what port does the server run on?"
4. **When two agents could handle it**, pick the one whose domain is the primary concern.
5. **"Team, ..." → fan-out.** Spawn all relevant agents in parallel as `mode: "background"`.
6. **Anticipate downstream work.** If a feature is being built, spawn the tester to write test cases from requirements simultaneously.
7. **Issue-labeled work** — when a `squad:{member}` label is applied to an issue, route to that member. The Lead handles all `squad` (base label) triage.

