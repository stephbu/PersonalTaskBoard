# Test strategy

Use focused suites while developing, then run full verification before handing off changes. A focused pass is not a substitute for the complete build, contract checks, browser evidence or target-runtime checks.

## Focused tests

Run from the repository root. First run `bash src/Build/build.sh` to resolve and install the repository SDK and frontend dependencies. Focused backend and contract commands use that SDK, build the test project with locked NuGet restore, and do not resolve a new stack or publish the application. They do not rebuild frontend assets.

```sh
bash src/Build/test.sh list
bash src/Build/test.sh backend sqlite-revisions worker-sessions
bash src/Build/test.sh backend oauth-http-mcp-refresh
bash src/Build/test.sh web accents refresh
bash src/Build/test.sh web
bash src/Build/test.sh browser
bash src/Build/test.sh contracts
bash src/Build/test.sh local-tls
```

`list` prints current backend suite names and web test names. Backend names must match exactly; multiple suites run in the given order, and unknown or duplicate names fail before any proof runs. `backend --all` runs every default backend suite. Each suite prints its elapsed time. Web names correspond to `src/Tests/Web/NAME.test.mjs`; omitting names runs all those files. Browser names correspond to `src/Tests/Web/NAME.browser.cjs`; `browser` runs them serially against built frontend assets. See [browser prerequisites and branded channels](phase-5-acceptance.md#reproduce). Contract checks validate current pre-release schemas/routes and the human OpenAPI runtime proof; historical drafts are not compatibility gates before v1-complete. `local-tls` tests certificate setup in temporary directories, using OpenSSL; trust-store and VS Code operations are mocked.

Backend suites divide the original executable proofs at independent fixture/scenario boundaries:

- `envelopes`, `sqlite-*` and `worker-*`: command, storage, lifecycle, replay, permissions and contention proofs.
- `human-auth`, `administrator`, `invitations` and `states`: human identity, account/board administration and state workflows.
- `oauth-*`: protocol rules, credential and authorization workflows, and HTTP/MCP integration with and without refresh enabled.
- `search`: query parsing and storage-backed search behavior.
- `behavior-settings`: durable defaults and overrides, authorization, retries and cursor invalidation.
- `phase-five-acceptance`: Done reopening/claiming and reconciliation after rerank/move/delete using real SQLite.
- `board-movements`: opt-in feedback counts from immutable history, quiet baselines, human/worker/removal moves, replay, role/generation invalidation and deleted-card privacy.
- `human-contract`: registered HTTP routes plus sampled actual response schemas, conditional workflows and permission failures against the embedded current OpenAPI file.

The full backend runner uses the same suite registry and preserves the existing scenario order. Existing special-purpose proof arguments remain available for the container demo and child-process restart proofs. The current human OpenAPI file is explicitly allowlisted and embedded in the test assembly, so the shared registry includes its route/payload proof on both host and Linux. No other documents are added to the container context. Add new independent scenarios to the appropriate registry so focused and full runs both include them. Keep fixtures isolated and clean up their own resources. Do not run simultaneous builds against the same checkout/output directories; these commands do not implement build-output locking.

## Full and targeted runtime verification

`bash src/Build/verify.sh` uses the recorded stack, installs locked frontend dependencies, checks contracts, runs all web tests, builds frontend assets, builds the solution, runs all backend suites (including human OpenAPI), publishes and tests suite selection, local TLS helpers and weekly stack rechecking. `bash src/Build/build.sh` first rechecks the supported LTS stack if the last check is over 7 days old (or with `--refresh`) and installs its SDK if needed. Neither command runs the optional browser proofs.

For browser UI changes, run the relevant `src/Tests/Web/*.browser.cjs` proof with Playwright and Chromium as described in [Phase 5 evidence](phase-5-board-api.md). The browser proofs use a production frontend build; run them sequentially when running more than one. They do not replace real Google or client integration evidence.

For Linux container changes and container verification, use `python3 src/Build/test-apple-containers.py` after building frontend assets. It executes the full default backend registry inside the pinned Linux ARM64 SDK, builds the image and checks the documented runtime isolation and restart behavior. Host-only focused runs do not establish Linux, persistence, TLS or real authentication coverage. See [build and verification](build-and-verification.md) for prerequisites, evidence and limitations.

## Planned Phase 5B coverage

[Access-request tasks AR-01–AR-08](board-access-requests.md) require new tests when implemented; no access-request suites or routes exist yet. Add independent backend scenarios to the shared registry and sample actual implemented payloads in `human-contract`. Cover the home/board/session entry matrix; 401 versus unavailable-board versus transient service errors; trusted applicant identity and own-request isolation; unknown/private-target non-disclosure; human-only decisions; exact replay and dropped responses; expiry, quotas, cancellation and competing decisions; existing membership and no revival after removal/disable. Use real SQLite and controlled time for state/races. Browser proofs must preserve the board destination through sign-in, avoid automatic request submission, keep scope/status clear and work with compact/optional labels and keyboard/touch. L7 remains a separate real-account/Chrome/Edge gate. AR-09 adds request-state sanitization and generation-invalidation tests to Phase 6; it does not pull snapshot implementation into this planning change.

## Verification of suite selection

On 2026-12-23, with Node 24.3.0, .NET SDK 10.0.405 and the stack in [stack.json](../src/Build/stack.json):

- `bash src/Build/verify.sh` passed all 34 backend suites, 21 web tests, contract checks and the three suite-runner regression tests. `test.sh backend` with multiple names, `backend --all`, `web` with selected and all names, and `contracts` also passed. Invalid and duplicate selections were rejected.
- Host suite timings included 3.23 s for `sqlite-contention` and 3.26 s for `worker-atomic-failures`; both deliberately exercise exhausted lock contention. Timings vary with the machine and load and exclude build/restore time.
- Apple Containers 1.2.0 ran `python3 src/Build/test-apple-containers.py`: the full Linux ARM64 backend registry and publish, context tests, runtime isolation, HTTP and restart checks passed. The test image digest was `sha256:92728d4be4ad46b6803b9dfb7ef51edd72d0941338827b17bb579da1f0b1528d`. The runtime reported UID/GID 1654, zero effective capabilities, NoNewPrivs 0 and Seccomp 0. The suite-runner regression script and human OpenAPI proof ran on the host, not in this Linux test.

These are deterministic test and container-smoke results, not evidence of durable-volume recovery, authenticated live clients, dependency scanning or browser verification.

## Board-role contract transition

On 2026-12-29, from a dirty tree based on `85fd9ab60e0a`, host verification used Node 24.3.0 and .NET SDK 10.0.405. The recorded-stack `verify.sh` steps passed using existing dependencies rather than running `npm ci`: contract checks, 20 web tests, frontend build, the full backend registry and publish, suite-runner and local TLS tests, and the HTTP v2 OpenAPI runtime proof. Six Chromium browser scenarios passed across agent setup, member administration, behavior settings and polling. The first manual build attempt omitted the script's SHA-256 SourceLink environment settings and failed; rerunning with those settings passed.

Apple Containers 1.2.0 ran `python3 src/Build/test-apple-containers.py` again after adding legacy human-grant and retired-route regression tests. The Linux ARM64 backend registry and runtime isolation/restart checks passed on dirty-tree image `sha256:b2a73147b397ca164f52201294a0986dbf6fddeb6c0d421680cdd07aa8fb150b`. PID 1 reported UID/GID 1654, zero capabilities, NoNewPrivs 0 and Seccomp 0. The v3 client reconnect, real authenticated permissions, durable-volume recovery and dependency scanning were not established by these checks.
