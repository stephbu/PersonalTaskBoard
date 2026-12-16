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
DOTNET_CLI_HOME=/tmp/ptb-dotnet-home .dotnet/dotnet dev-certs https --trust
mkdir -m 700 -p data/certs
DOTNET_CLI_HOME=/tmp/ptb-dotnet-home .dotnet/dotnet dev-certs https \
  --export-path "$PWD/data/certs/localhost.pem" --format Pem --no-password
chmod 600 data/certs/localhost.pem data/certs/localhost.key
bash src/Build/verify.sh
bash src/Build/run-local-google.sh
```

The key is unencrypted PEM inside a private ignored directory; do not copy it into an image. Trust changes may prompt through macOS Keychain. Never bypass a browser TLS warning. Open `https://localhost:7443/setup`, sign in with Google, and inspect the verified issuer and subject. Discovery grants no board access.

To explicitly select that verified account as owner, stop the task host, bind the subject with an operator-chosen display label, and restart:

```sh
python3 src/Build/prepare-local-google.py \
  --owner-subject '<verified subject from setup>' --owner-name '<display label>'
bash src/Build/run-local-google.sh
```

The helper writes `data/local-settings.json` with mode 0600, refuses to replace an existing different owner binding, and fixes the issuer to canonical Google. It never infers ownership from whichever account signs in first. `Security__Administrator__PrincipalName`, `Security__Administrator__Issuer` and `Security__Administrator__Subject` environment overrides also map to these configuration fields; the label is not authority. Normal startup uses the same command and private files, with persistent database and security state under `data/runtime/{db,keys}`.

Reload `/setup`; the existing secure cookie should survive restart. Submit the initial-board form. Repeating setup opens the same named board. Sign in with a second Google account and verify its `/api/v1/boards` response is empty and direct private-column reads return 404. The private operator configuration, downloaded registration, database, certificate and key material must remain excluded from Git and the source-only container context.

The committed [Phase 3 evidence](phase-3-human-auth.md) distinguishes deterministic TestServer proofs, Linux container proofs and actual Google/browser evidence. Public origins, WSL2, Compose and authenticated container deployment remain later deployment work.
