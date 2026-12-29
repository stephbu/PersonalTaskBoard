# Phase 3 — Human sign-in and owner setup

This is historical Phase 3 evidence. The current human API is [HTTP v2](contracts/human-v2.openapi.json); see the [board-role migration](contracts/v3/migration.md).

Implemented 2026-12-16 after Phase 2 commit `12c8f02`. Phase 3 exit evidence is complete, including the live second-account privacy check. The standards/specification review and follow-up fixes are recorded in [the review](phase-3-review.md).

## Authentication and authorization

The first-party `Microsoft.AspNetCore.Authentication.OpenIdConnect` 10.0.16 handler authenticates against fixed Google discovery over validated HTTPS. It verifies signature, issuer, audience, expiry, nonce and correlation state; authorization code redemption uses S256 PKCE. No OAuth-server library, development login, test-login endpoint or bearer authentication has been introduced. Test-provider configuration exists only in the test assembly.

Google mode requires a configured canonical Kestrel HTTPS endpoint and owner-private PEM certificate/key files. Startup checks that they load as a matched private-key certificate, are current, and cover the localhost SAN; missing or unusable TLS cannot report ready. Browser/client trust remains an operator check. The canonical Phase 3 origin is `https://localhost:7443`, with exact callback `/signin-google`. Authentication/setup/API requests reject other hosts and plaintext HTTP; forwarded headers do not change the origin. Return paths must be local and cannot contain alternate authority, backslash, control-character or encoded-delimiter tricks. Callback responses suppress referrers and caching; ordinary request/authentication logs cannot disclose callback values or correlation cookies.

Google's supported query callback is used with Secure/HttpOnly SameSite=Lax nonce and correlation cookies. A real in-app-browser attempt using the handler's default cross-site form POST failed because its correlation cookie was absent. The query callback succeeded without relaxing correlation, nonce, issuer or token checks. Missing correlation cookies still deny in the regression proof. Start a fresh sign-in after an expired/failed attempt; never resend an old callback.

Only validated Google issuer/subject become server-protected local identity claims. Email is a display label when verified; it never grants authority. A stable application principal ID hashes the canonical issuer/subject pair. A fresh random browser-session binding scopes application operation envelopes. The `__Host-Kanban` cookie is Secure, HttpOnly, SameSite=Lax, path `/`, with an eight-hour non-sliding ticket lifetime. Google tokens are not saved in the cookie. Current identity-enabled state is checked on each authenticated request and in application transactions; signing in again never re-enables a disabled identity.

With Google configured and no owner binding, `/setup` and `/setup/identity` expose only the current verified identity. Board storage is not initialized and `/api` fails closed. The operator must explicitly configure all three `Security:Administrator:{PrincipalName,Issuer,Subject}` values. A label alone, an incomplete binding, wrong issuer or another signed-in subject cannot acquire owner access. No first-user promotion occurs. Configuration is read at startup; change it through the private operator file and restart.

The direct-human actor is internal to the server and constructed only from the protected Google cookie. Request DTOs cannot choose actor ID, session binding or human authority. Worker actors remain non-human; application-owned delegated/workload authentication comes in Phase 4. Board grants are always evaluated inside the existing transaction.

## Setup and application changes

Owner setup creates one named empty board with Ready/Doing/Done columns. A durable installation marker makes repeated setup idempotent across distinct operation IDs, browser sessions and restarts; it does not rename or duplicate the original board. Additional board creation grants no implicit access to other identities. Existing transactional history/audit/result recording applies.

Human Contributors can edit or move unclaimed cards without a worker claim. Movement requires current content-state and both affected column-order revisions, source/destination grants, a live card and the same board. It preserves tags and appends at lowest destination priority. A live claim prevents this human path; agents cannot invoke it. Workers continue to use the Phase 2 ownership-protected finish operation.

Schema **3** adds the initial-board marker. Empty installations receive the full schema; existing schema 1/2 databases are refused, not silently upgraded. The snapshot/maintenance upgrade gate remains Phase 6. The locally initialized Google installation started empty.

## Minimal human API

Domain mutation bodies carry `operationContext` and `operationNonce`, plus the typed application-command fields. Cookie-authenticated mutations and logout require the antiforgery token in `X-CSRF-TOKEN` (the setup form uses the generated hidden field). `/auth/session` issues that token even during identity discovery. API challenges return 401/403 rather than HTML login redirects.

| Route | Purpose |
| --- | --- |
| `GET /auth/login?returnUrl=/setup` | Google challenge with validated local continuation |
| `GET /signin-google` | First-party Google callback |
| `GET /auth/session`, `POST /auth/logout` | CSRF token and local session logout |
| `GET /setup`, `GET /setup/identity` | Setup UI and current verified identity |
| `POST /setup/board`, `POST /api/v1/setup` | Idempotent owner-only initial-board setup |
| `POST /api/v1/operation-contexts` with `{}` | Human-session operation envelope; worker arguments currently reject |
| `GET/POST /api/v1/boards` | Authorized board list / human-Admin board creation |
| `GET /api/v1/columns/{id}`, `GET /api/v1/columns/{id}/cards` | Authorized column and card reads |
| `GET /api/v1/cards/{id}`, `POST /api/v1/cards` | Authorized card read / creation |
| `POST /api/v1/cards/edit`, `/move`, `/tags`, `/rank` | Typed shared human mutation adapters |
| `POST /api/v1/grants` | Human-Admin board grant to an existing identity |

Mutation results follow the draft `outcome`/`replayed`/`committedAt`/`retainUntil`/`data` envelope; internal encrypted replay payloads are not wire response fields. HTTP errors distinguish missing preconditions (428), stale preconditions (412), expired operations (410), permission denial (403), missing resources (404), contention (503), invalid input/envelope (400) and remaining conflicts (409). Complete CRUD/subresource adapters, opaque revision ergonomics, UI and pagination controls remain Phase 5; the Phase 0 draft is not an assertion that every endpoint is live. MCP remains unavailable. GET/HEAD liveness short-circuits before cookie authentication and remains independent of Google/storage, including when a browser sends its session cookie; readiness stays 503 during discovery and checks initialized storage/configured-owner availability thereafter.

## Evidence

- Local build: zero warnings/errors. The deterministic suite exercises the actual ASP.NET OIDC and cookie handlers through TestServer, with a signed test Google backchannel and real SQLite. It covers missing binding, wrong subject, issuer/audience/nonce/state/signature/expiry, missing correlation, safe redirects, canonical HTTPS, cookie attributes/forgery/expiry, CSRF/logout, immediate disable and no re-enable, private-board denial, idempotent setup and human/agent claim boundaries.
- macOS sandboxed `WebApplication.CreateBuilder` stalled before application configuration; the isolated test has a bounded timeout and succeeds with normal host permissions. Local ASP.NET verification runs outside that sandbox. This does not replace Linux proof.
- Apple Containers runs the complete proof suite on Linux ARM64, checks source-context exclusion, non-root UID 1654, zero capabilities, read-only root, resource limits, bounded scratch and stop/start behavior. The disposable HTTP shell rejects the now-present private API with 400 for noncanonical/plaintext access; readiness is 503 without identity configuration. This smoke test does not claim authenticated container deployment or persistent-volume certification.
- Real localhost HTTPS: trusted certificate; live Google issuer/subject discovery succeeded; explicit private owner binding applied; the existing Google cookie survived process restart; owner setup created the named empty board; a second distinct setup operation returned the same board; owner board listing succeeded. Personal identifiers, secrets, cookies and keys are excluded from committed evidence.
- **Live second-account privacy passed:** a second real Google account authenticated successfully; `/setup/identity` confirmed a distinct validated Google subject with the owner binding still configured. Its `/api/v1/boards` response was `{"outcome":"success","boards":[],"nextCursor":null}`. A direct request to the known private column failed without returning column data; the in-app browser exposed only a generic HTTP-response failure, so no exact live status is claimed. The deterministic handler/SQLite proof separately verifies the expected 404. Personal account identifiers are excluded from this evidence.
- NuGet restore initially detected `Microsoft.Bcl.Cryptography` 10.0.2 transitively. A direct pin to patched **10.0.16** resolves the advisory; it was not suppressed. [Microsoft advisory](https://github.com/advisories/GHSA-jhxf-6qff-p2jg).

Commands: `bash src/Build/verify.sh`; `python3 src/Build/test-apple-containers.py`; focused auth loop: `.dotnet/dotnet run --project src/Tests/Kanban.Tests -c Release --no-build -- --human-auth-proof` with `DOTNET_CLI_HOME=/tmp/ptb-dotnet-home`. Use [local Google setup](google-local-setup.md) for private configuration and normal startup. Final verification passed **221 checks** on macOS and Linux ARM64: 8 envelope, 65 Phase 1 SQLite, 84 Phase 2 worker and 64 Phase 3 checks. The final Apple image digest is `sha256:777259b67bfe111bce76ba53a54e9c42d7ed039a7d2fe5d448938d0d48339c62`. Runtime security and stop/start checks passed; the disposable application container was removed and the shared builder retained. Ordinary trusted-TLS liveness returned 200; an anonymous request to the private HTTPS board API returned 401.

Known Apple isolation limitations remain `NoNewPrivs=0`, `Seccomp=0`; no OS image scanner/signing/provenance proof was performed. These are recorded limitations, not claims of equivalent kernel hardening.

## User Principal and local demo follow-up

Administrator configuration now accepts `Security.Administrator.UserPrincipal`. Completed validated Google enrollment durably pins issuer/subject in private `keys/administrator-binding.json`; preserve this file across recreation and exclude it from portable exports. Existing state without its required pin fails closed. See [Google setup](google-local-setup.md) and [persistent Apple demo instructions](local-demo.md).
