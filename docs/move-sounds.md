# Task move sounds prototype

Requested 2026-12-29: advance a looping musical phrase on **any committed move between states**, including agent moves. Enable the speaker button in the board toolbar, or the checkbox in **Board setup → General**. That section also has volume and a phrase preview. Sound starts off on every page load and board switch; volume starts at 20%. Preferences apply to this tab. System volume and mute are untouched.

Each successful refresh observes an authorized movement count. Human movement, worker finish and each live-card migration during state removal count once. Creates, text/tag edits, priority changes, claim acquisition/release, deletion/restoration, same-state no-ops and exact mutation replays do not advance the phrase. Remote moves arrive on the selected device refresh interval, not immediately. Counts include cards outside loaded pages and round trips between polls. Preview leaves the movement position unchanged.

Initial enablement, returning from a hidden tab, reconnecting after offline and invalidated cursors establish a quiet baseline; no historical backlog plays. Muting cancels scheduled notes. Access loss stops sound; transient failures require explicit re-enablement. Role/generation cursor changes rebaseline quietly. No sound request is sent while disabled. This is per-tab feedback, so enabling two tabs can produce two sounds. Browser/OS muting and suspended audio contexts may keep it silent.

Rapid bursts advance the phrase by every counted move but play at most eight notes per observation and keep the movement queue under roughly two seconds. Surplus audible notes are skipped. The explicit preview plays the short phrase. Notes are equal-length synthesized triangle tones with a short gain envelope, rather than a recorded orchestral performance. Movement timing determines rhythm.

## Score provenance

The pitches were transcribed from **Paul Dukas's original autograph score, signed May 1897**, held by the Bibliothèque nationale de France: [Gallica btv1b525101933](https://gallica.bnf.fr/ark:/12148/btv1b525101933). Wikimedia Commons provides the scan as page **21 of 90**, manuscript score page **9**, bassoons 1/2 in unison at rehearsal **7**. Its image metadata identifies Dukas, the 1897 manuscript, BnF credit and public-domain status. This edition is over 95 years old. The phrase uses the original score; no film arrangement, recording or modern edition was used.

[Commons source scan](https://commons.wikimedia.org/wiki/File:L%27apprenti_sorcier_-_scherzo_-_(musique_de)_Paul_Dukas_;_texte_d%27apr%C3%A8s_une_ballade_de_Goethe_;_traduction_Henri_Blaze_(manuscrit_autographe)_-_btv1b525101933_(21_of_90).jpg)

The first twelve successive pitches, read in bass clef with the four-flat key signature and written naturals, are **F3 C4 C3 D3 E3 F3 A♭3 F3 A♭3 G3 F3 E3** (MIDI **53 60 48 50 52 53 56 53 56 55 53 52**). They loop in `src/Kanban.Web/moveSounds.ts`; the score's rests, durations and orchestration are not reproduced by this interaction prototype. The cropped source below contains the opening notes and the key signature for review.

![1897 autograph bassoon opening](music/dukas-1897-bassoons.png)

## Query and storage

`GET /api/v2/boards/{id}/movements` is a human-session-only, board-Reader query with `Cache-Control: no-store`. It returns `outcome`, `moves` and an opaque `cursor`; omitting a cursor returns zero plus a current baseline. Cursor scope includes board, human principal, installation generation, Admin status and membership revision. Bad scope/input returns 400, invalidated scope returns 409, absent access returns private 404, absent session 401. It never returns card contents or actor identities. No new schema, table, business-history writes or general event stream is introduced.

Counts use existing immutable `card.moved` and `card.finished` history. Human movement now attributes its history resource to the card (previously its source column); permission checks still cover the card and both columns. Existing column-attributed human move history is not reconstructed or counted. This does not affect normal operation because enablement starts from a fresh baseline. Reader/Contributor queries omit currently deleted-card history, matching existing history privacy. Admin can observe it. Multi-card state removal counts each emitted card move within its transaction.

## Checks requiring the owner

- In actual Chrome and Edge, enable sound with a click/tap. Move a card between each pair of states, then finish work with a real agent/client. Confirm a note after refresh and that the phrase/volume is pleasant on the target speakers.
- Confirm mute cancels queued notes, preview is recognizable and volume is comfortable; reload and switch boards to confirm sound starts off. Browser autoplay is gesture-dependent ([Chrome documentation](https://developer.chrome.com/blog/autoplay/)).
- Hide the tab or go offline while another client moves cards; return and confirm old changes stay quiet. Move again and confirm sound resumes.
- Keep L1–L7 account/client/display acceptance separate. Deterministic and simulated browser proofs do not establish real device acoustics, branded-browser autoplay or real client integration.

## Verification

On 2026-12-29, all checks ran against the dirty feature tree based on `79f71f4` with Node 24.3.0, .NET SDK 10.0.405/runtime 10.0.16 and Apple Containers 1.2.0:

- `bash src/Build/verify.sh`: passed 41 backend suites, 23 web tests, current 58-operation HTTP contract, production bundle, publish, three suite-runner and twelve local-TLS helper tests. Locked frontend install reported zero npm advisories; no dependency versions changed.
- `NODE_PATH=/Users/stephbu/.cache/codex-runtimes/codex-primary-runtime/dependencies/node/node_modules PLAYWRIGHT_BROWSERS_PATH="$PWD/work/cache/playwright" bash src/Build/test.sh browser`: all 11 scenarios passed serially in Chromium, including sound enablement, quiet baseline, remote round trips, deduplication, offline/visibility resets, volume/preview, mute, access loss, reload and board switch. AudioContext is simulated in this proof; it checks scheduling and controls, not physical sound.
- `python3 src/Build/test-apple-containers.py`: all 41 backend suites and publish passed in pinned Linux ARM64, followed by image/runtime/HTTP/stop-start checks. Dirty-tree test image: `sha256:fc5169186426f3316c4fcc0fbea806cf8b07b02b5e6ade6e37b899150181d1a7`. Runtime UID/GID 1654, zero capabilities, read-only root and restricted writable scratch passed; NoNewPrivs 0 and Seccomp 0 were observed.

Pinned base digests remain in [stack.json](../src/Build/stack.json): SDK `sha256:75e4e163eab3277548a21815b44d3ac4aef3ecfd86150ab7543ba9074555dc2e`, ASP.NET runtime `sha256:5efca42a75c78c16876e36912483be9152f5b26948a83500c364a2a0c9d61b04`. No OS vulnerability scan, signing/provenance verification, durable-volume recovery or real Google/client/browser-acoustics acceptance is claimed. Demo deployment evidence follows after pushing the clean source revision.

## Local demo receipt

The feature was committed and pushed as `79782dac956a845e03669c5f3a0042c0f29f75f80eac17958285abeddcae59f5`. `python3 src/Build/demo.py up --recreate` refreshed the demo once from that clean tree, preserving its existing named data/private volumes. The build repeated the 41 Linux backend suites. Runtime isolation, trusted HTTPS, anonymous authentication rejection and readiness passed. `demo.py status` reported ready; `local-tls.py probe` verified the configured certificate.

The running container's image descriptor matches `personaltaskboard:demo`: `sha256:ee7b9f71eeb656837041fee5a4fec7d5da34e503aed00008a82416eb338702f9`. Image labels identify the full pushed feature revision and `io.personaltaskboard.source-dirty=false`. This receipt is a documentation-only follow-up; the running application intentionally stays on the verified feature revision. No fresh real Google sign-in, client move or physical sound test was performed by these probes.
