# Container disk layout

Consolidated 2026-12-15. Proposed path/permission contract supporting the confirmed Docker, persistent-storage, and automated-TLS requirements. See [operations](operations.md) and [readiness](implementation-readiness.md). No ACME client, proxy, or cloud service is selected here. Paths are configurable defaults to finalize during deployment design.

## Layout and mount contract

| Application path | Contents | Persistence | Application access | Other writer / owner |
| --- | --- | --- | --- | --- |
| `/app` | Published ASP.NET Core application and built React assets | Immutable image | Read-only | Image build |
| `/data/db` | SQLite database and all journal/WAL/SHM sidecars | Durable local-compatible volume | Read/write | Application only; no helper writes |
| `/data/keys` | Protected application Data Protection/key material when not in an external key store | Durable restricted storage | Required key access | Application; deployment operator controls protection |
| `/data/snapshots` | Completed local sanitized snapshots, if local retention is enabled | Durable volume | Read/write | Application snapshot service |
| `/data/staging` | Incomplete export/import staging and validation workspace | Writable, bounded; may share durable volume | Read/write | Application only |
| `/run/secrets` | Mounted deployment credentials/configuration secrets | Supplied by deployment secret mechanism | Read-only, only required secrets | Deployment operator; helper gets separate needed credentials |
| `/certs` | Issued TLS certificate chain and private key in the selected Kestrel-compatible format | Separate durable certificate mount | Read-only | ACME helper or certificate delivery mechanism |
| `/acme/state` — helper path, not an application mount | ACME account key, issuance metadata, renewal state, required client archive/live layout | Separate restricted durable helper volume | None | ACME helper only |
| `/acme/challenges` | HTTP-01 challenge response files, if this validation method is selected | Shared writable helper/read-only app mount; tokens are transient | Read-only | ACME helper writes |
| `/tmp` | General disposable runtime scratch files | Ephemeral writable storage | Read/write | Each container has its own scratch area |

These are logical boundaries; choose actual volume assignments deliberately. Key material may use a separate volume rather than the application's main `/data` volume. Do not mount `/data` as a static-files root. Separate application database ownership from helper state ownership. No writable application binaries are required.

## Initial local deployment

Start with localhost HTTPS and a locally trusted development certificate supplied read-only through `/certs`; no ACME helper, account-state volume, or challenge mount is needed. Keep the private key excluded from application snapshots. Register the exact localhost Google callback, including port and path. Custom `.local` aliases require their own DNS/mDNS, certificate, and identity-provider validation; they are not interchangeable with localhost. Public issuance/renewal is a subsequent rollout step.

## Direct HTTPS with an ACME helper

Kestrel may terminate public HTTPS directly. A helper can run as a host job, a scheduled container, or an appropriate sidecar; no permanently running reverse proxy is implied.

1. The helper performs issuance/renewal using its own durable account/state directory and only the credentials required by the selected challenge method.
2. It validates/stages a complete matching certificate/key pair, then publishes a new complete generation into the certificate volume. Never expose a partially replaced pair as active.
3. The application reads the certificate through its read-only mount. Configure and test certificate reload or a controlled application restart; issuance success alone does not prove the served certificate changed.
4. Preserve a last-known-good certificate and report renewal/activation failures and approaching expiry to human Admins. Certificate lifetime is independent of snapshot retention.

If the chosen ACME client uses symlinks between live and archive directories, mount the complete required tree or publish a complete independent certificate generation. Do not assume a single-file bind mount tracks file replacement. Define non-root UID/GID access explicitly: the helper can write private keys, the application can read only the TLS key it needs, and neither receives unnecessary access to the other's data. Private keys and ACME account keys never become public challenge content.

## Challenge-method implications

**HTTP-01 option:** the helper writes only token files under the shared challenge root. Kestrel exposes only their token responses at `/.well-known/acme-challenge/{token}`, with no authentication redirect, directory listing, or traversal outside that root. The HTTP listener must allow validation before a usable TLS certificate exists; do not make bootstrap depend on redirecting the challenge to unavailable HTTPS. Document external HTTP/HTTPS port mapping and certificate-first-start behavior. Private application endpoints remain protected.

**DNS-01 option:** no challenge-files mount or HTTP challenge endpoint is needed. Keep DNS credentials scoped to the helper; the application need not receive them. DNS provider integration and record propagation handling depend on the helper selected.

**Managed Azure TLS option:** the platform may own issuance and termination; certificate/helper mounts may then be absent. This is an optional deployment mode, not a requirement to add a proxy to direct Kestrel hosting.

The ACME helper and validation method remain undecided. Hosting instructions must choose one complete workable path rather than imply all helpers share a directory format.

## Persistence, snapshots, and restore

- Container recreation preserves the database, required application keys, and certificate/helper state through their appropriate mounts or external stores.
- Portable application snapshots are produced by the snapshot service, not a recursive copy of `/data` or any whole volume. SQLite may itself contain excluded authentication material, so directory exclusion alone cannot sanitize an export.
- Include the agreed application data/history/settings; exclude keys, credentials, active sessions/tokens, TLS private material, ACME account state, scratch files and incomplete snapshots. Host recovery of excluded security material is a separate operator responsibility.
- Restore cannot overwrite mounted deployment secrets, TLS/ACME state, or the configured installation owner. New authentication/session state follows the agreed restore invalidation policy.
- Limit staging size and clean abandoned transfers safely. Publish completed snapshots separately from staging so retention and downloads never treat partial files as valid snapshots. Avoid snapshot exports recursively embedding existing snapshot files.
- Application logs go to standard output/error for the host logging system; do not put secret-bearing logs in exported data directories.

## Windows / WSL2 equivalent

Provide a WSL2-compatible Compose setup using the same logical paths and persistence/security boundaries. Document how Windows host, WSL distribution, and container paths map to each mount; prefer a validated Docker-managed or Linux-local SQLite volume rather than assuming Windows filesystem shares satisfy database semantics. Keep certificate delivery read-only and verify trust where the browser and MCP clients actually run. Account for host/WSL permissions and protect private keys. The WSL2 configuration must preserve the same no-authentication-bypass rule and exact localhost Google callback behavior. Select and verify the Docker runtime integration and platform-specific commands during implementation.

## Verification and remaining choices

Verify non-root permissions, restart persistence, SQLite sidecar handling, secret exclusion, challenge serving/bootstrap, certificate replacement visibility, reload/restart behavior, helper failure isolation, and cloud-volume filesystem compatibility. Prevent concurrent helpers from corrupting issuance/account state.

Choose the ACME helper and challenge method, certificate format, volume names/ownership, certificate activation mechanism, and cloud mounting service during deployment design. No container or certificate automation has been implemented by this document.

## User Principal and local demo follow-up

Administrator configuration now accepts `Security.Administrator.UserPrincipal`. Completed validated Google enrollment durably pins issuer/subject in private `keys/administrator-binding.json`; preserve this file across recreation and exclude it from portable exports. Existing state without its required pin fails closed. See [Google setup](google-local-setup.md) and [persistent Apple demo instructions](local-demo.md).
