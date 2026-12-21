# Local Apple Containers demo

From the repository root:

```sh
python3 src/Build/demo.py up
```

Open https://localhost:7443. Prerequisites: Apple Containers running, the recorded local .NET SDK and npm, and private Google client/certificate configuration prepared using [Google local setup](google-local-setup.md). The script uses `data/local-settings.json` by default; `--config` selects another private configuration. Configure `Security.Administrator.UserPrincipal` with your Google email. SDKs, credentials and operational state stay excluded from Git and image build inputs.

## Distroless runtime

After upgrading an existing demo, run `python3 src/Build/demo.py up --recreate` once to replace its image and mount configuration. The app runs on the [Azure Linux distroless ASP.NET image](build-and-verification.md#azure-linux-distroless). Use `demo.py check` for runtime checks. There is no interactive shell inside the app container.

The one-shot volume helper uses the separately pinned `provisionImage` and exits before startup. The local demo mounts a single compiled verification assembly from `work/runtime-probes/<digest>` read-only at `/probe`. Keep that directory until the demo is removed or recreated. The assembly checks permissions without reading credential contents. The production image contains neither the helper nor the verification assembly.

## Lifecycle

```sh
python3 src/Build/demo.py up --no-build
python3 src/Build/demo.py up --no-build --recreate
python3 src/Build/demo.py restart
python3 src/Build/demo.py status
python3 src/Build/demo.py check
python3 src/Build/demo.py verify-volume
python3 src/Build/demo.py stop
python3 src/Build/demo.py down
```

`up` builds the locked frontend, separate proof image and minimal runtime image using recorded official base-image digests. The [disposable SDK](build-and-verification.md) compiles both targets in one run. Only the dependency caches persist under `work/cache/`. The runtime probe still uses the local SDK. `--no-build` reuses the images. `--recreate` replaces only this repository's labeled demo container. Stop/down preserve both named volumes. No blanket pruning or automatic persistent-volume deletion occurs. Stop any native listener using port 7443 first.

The default container is `personaltaskboard-demo`. Its data volume persists database and private security keys; its separate private volume holds protected Google and HTTPS files, mounted read-only. Provisioning copies only the required credentials and an existing matching verified administrator pin. It never copies the source database, token grants or Data Protection keys. Without an existing pin, complete the configured principal's real Google sign-in, then restart once to activate initial enrollment. See [identity enrollment](google-local-setup.md) for the Gmail/Google-hosted authority requirement.

## Isolation and verification

The application runs as UID/GID 1654, with zero capabilities, a read-only root, 64 MiB scratch, two CPUs, 512 MiB memory and bounded process/file limits. Only 127.0.0.1:7443 is published. The container listener uses 0.0.0.0 internally while issuer, callback and HTTPS identity remain https://localhost:7443. A short-lived provisioning helper has only required ownership capabilities; the application never runs as root. Private staging lives under ignored `data/demo/` with owner-only permissions.

`check` validates HTTPS with the configured certificate trust and hostname, frontend HTML, liveness, readiness, unauthenticated API denial, effective UID/capabilities, publication, file modes and denied writes. `verify-volume` runs the real SQLite locking/concurrency/restart proof in a separate test image built on the same distroless ASP.NET base on a uniquely named disposable ext4 volume, then removes only that proof volume. It never mounts demo data or credentials into the test image.

Verified on Apple Containers: hardened HTTPS demo startup; real Google Administrator setup; board and authenticated cookie surviving image recreation; actual named-volume SQLite proof. The earlier pre-distroless runtime image manifest was `sha256:ef9b7d089ceb30fca78bc400d48e76822538676d7ec4427dfc8e5ff46cc6e768`. Static assets are staged as readable public inputs while private source credentials remain untouched. This is local demo evidence, not a production deployment certification.

References: [Apple volumes](https://github.com/apple/container/blob/main/docs/volumes.md), [Apple command reference](https://github.com/apple/container/blob/main/docs/command-reference.md), [Google identity authority](https://developers.google.com/identity/gsi/web/guides/verify-google-id-token).
