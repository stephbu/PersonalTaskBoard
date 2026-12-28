# Local Google client registration

Phase 3 local registration and private startup. See the evidence document for completed and pending live checks.

1. Open [Google Auth Platform](https://console.cloud.google.com/auth/overview), then select or create a project named PersonalTaskBoard.
2. Complete Branding with the application name, support email and developer contact email.
3. For an External app, keep its audience in Testing and add your Google account as a test user. Add a second account for the private-board access test.
4. Under Clients, create a **Web application** client named PersonalTaskBoard localhost. Register this exact **Authorized redirect URI**: `https://localhost:7443/signin-google`. The server-side OIDC flow does not need a JavaScript origin.
5. Download the client JSON into a private local directory. Do not paste the secret into chat or add it to Git.
6. From the repository root, run `python3 src/Build/configure-google.py --client-json /absolute/path/to/downloaded.json`. The helper validates the registered callback and stages a private, non-overwriting file at `data/secrets/google-client.json`. The existing Git exclusion and container context allowlist exclude this location. Remove the downloaded duplicate securely when no longer needed.

The staging helper validates registration only. Authenticated runs use trusted HTTPS, the first-party Google OIDC handler, persistent private Data Protection keys, and an explicit owner issuer/subject binding discovered from a validated Google identity. Registering a client does not grant board access or make the first signed-in user an administrator.

The localhost callback above is the concrete Phase 3 choice, replacing the draft `/signin-oidc` name. Additional deployment origins require separately registered exact callbacks.

Sources: [Google OpenID Connect](https://developers.google.com/identity/openid-connect/openid-connect), [Google server-side OAuth flow](https://developers.google.com/identity/protocols/oauth2/web-server).

## Private localhost startup

After client staging, prepare discovery configuration:

```sh
python3 src/Build/prepare-local-google.py
python3 src/Build/local-tls.py prepare
python3 src/Build/local-tls.py trust
bash src/Build/verify.sh
bash src/Build/run-local-google.sh
```

`prepare` needs OpenSSL with `req -addext` support. It creates a self-signed localhost certificate and owner-only unencrypted key under ignored `data/certs`, or reuses the configured pair after validating hostname, expiry and key match. It refuses to overwrite an existing or partial pair. The explicit `trust` command is macOS-only: review the displayed SHA-256 fingerprint and type `trust` to add SSL trust for localhost to the current user's Keychain. The private key is not imported. OS permission prompts may follow. For Windows and WSL trust, see [Windows setup](windows-wslc.md).

After startup, `python3 src/Build/local-tls.py probe` verifies the running server's HTTPS certificate matches the configured public certificate. If a changed certificate was not copied into an existing demo container, recreate that container using the documented demo command; do not overwrite keys automatically. Do not copy the private key into an image or bypass TLS warnings. Each client must trust the certificate in its own execution environment.

Configure the administrator by User Principal (email); no subject lookup is required:

```sh
python3 src/Build/prepare-local-google.py --administrator-principal your-account@gmail.com
bash src/Build/run-local-google.sh
```

Open `https://localhost:7443/setup` and sign in with that Google account. On fresh state, a completed, validated Google sign-in pins the configured principal to its canonical issuer/subject in private durable `keys/administrator-binding.json`. Restart once to activate the binding. Automatic enrollment requires a verified Gmail address or Google-hosted domain claim. A different first visitor cannot become Administrator. Existing pinned identities remain authoritative even if an email is later reassigned; missing pins on existing databases fail closed. Changing the configured email is not an owner-transfer mechanism.

The helper writes ignored `data/local-settings.json` with mode 0600 and refuses to replace a different existing owner configuration. `Security__Administrator__UserPrincipal` is the equivalent environment setting. Explicit issuer/subject configuration remains available for operator-managed identities, using the legacy `--owner-subject` and `--owner-name` options. Normal startup preserves database and security state under `data/runtime/{db,keys}`.

For the persistent Apple Containers demo, use [Local demo](local-demo.md).

Reload `/setup`; the existing secure cookie should survive restart. Submit the initial-board form. Repeating setup opens the same named board. Sign in with a second Google account and verify its `/api/v1/boards` response is empty and direct private-column reads return 404. The private operator configuration, downloaded registration, database, certificate and key material must remain excluded from Git and the source-only container context.

The committed [Phase 3 evidence](phase-3-human-auth.md) distinguishes deterministic TestServer proofs, Linux container proofs and actual Google/browser evidence. Public origins, WSL2 and Compose remain later deployment work.
