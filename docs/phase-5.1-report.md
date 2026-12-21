# Phase 5.1 report: release hardening

21 December 2026, branch `feature/phase-5`.

How each result was obtained:

- **Live**: against real browsers, containers or an emulator, on a separate production-overlay stack over HTTPS.
- **Integration**: through the HTTP API with a real PostgreSQL database.
- **Unit**: in isolation.
- **Blocked**: not possible here, with the reason.

Everything ran on one Windows 11 machine (Docker Desktop, 18 CPUs, about 11.4 GB for containers). The Android
node ran natively in WSL2 Ubuntu 24.04.

## A. Executive summary

Phase 5's open points were tested live, and what failed was fixed. New protections: TLS with pinned certificates
between control plane and nodes, and encryption of evidence files. Appium now works end to end with a standard
C# client on a real emulator. Eleven defects were found and fixed, the most important being:

- a new node returned no Appium address for its first Android session;
- anyone who could reach the API could make it buffer large node uploads before it checked who sent them;
- the script that creates production secrets wrote them outside the installation under Windows PowerShell 5.1;
- the GitHub Actions example let a branch name run as a shell command;
- one person's batch could hold up everybody else in the same project.

**Recommendation: ready for a controlled beta** (section R). Not tried: a public certificate, a node on a separate
machine, and GitHub-hosted CI.

## B. Original gaps and their state

| Gap after Phase 5 | Now |
|---|---|
| Appium not exercised with Phase 5 | Fixed one defect; live on Linux. Not repeated on Windows |
| Multi-user and tenant flows only integration tested | Live, two organizations and all roles |
| Rotation, revocation, drain not live | Live with two nodes |
| Downloads and warm pool not live | Live; warm pool defect fixed |
| API to node traffic unencrypted | TLS with pinned certificates; required in production |
| Evidence stored unencrypted | AES-256-GCM; on in production |
| HTTPS overlay never run | Live with a private certificate authority. Public certificate: **blocked**, needs a DNS name |
| No load test | Done against targets fixed beforehand |
| No security review | Internal review done (section L). No external one |
| CI not run on GitHub | **Pending**: needs a push. Its steps were run locally where possible |

## C. Accounts, roles and tenants (live)

70 checks on accounts and 44 on tenants passed: setup, sign-in and sign-out, refresh with reuse detection, lockout,
reset, invitations, role changes, key scopes, expiry and revocation. One organization could neither read nor change
the other's sessions, evidence, runs, nodes, keys or audit events, by id, key, sign-in or MCP. One further check was
first stopped by the rate limit and passed when repeated.

Fixed: invitation and reset links pointed to `http://localhost:8080` in production.

## D. Nodes and fleet (live)

Two nodes at once: pairing, one-time codes, placement, limits, drain, maintenance, secret rotation while a session
ran (37 calls, none failed), crash and restart, revocation. A revoked or cut-off node removes its sessions within
60 seconds. A node without TLS gets no work in production.

Not tested: a node on a separate physical machine.

## E. Appium and Android (live on Linux)

- The C# sample (`Appium.WebDriver`) on an Android 16 emulator: discover, start, connect with UiAutomator2, install,
  launch, find, tap, verify, screenshot, Logcat, quit, clean up.
- 26 checks over the API and gateway: wrong and missing tokens, another tenant, a view-only key, forbidden
  capabilities and `mobile: shell`, session id mapping, H.264 over `wss`, touch, rotation, UI hierarchy and an intact
  MP4 recording. One of my expectations was wrong: a view-only key may read device facts, by design.
- Two sessions for one AVD: the second waits. After the agent was killed, the session ended with a reason, the next one
  got the emulator, and an abandoned session expired and was cleaned up.
- After a normal stop, no emulator, Appium or UiAutomator2 process was left. The local ADB server stays, by design.
- No ADB, console or Appium port is reachable from outside; they listen on loopback only.
- The repository's three Android E2E tests pass.

Fixed: `webDriverUrl` was empty unless Appium was already running, so the first session on a new node had none.

**Windows:** the Windows Android path was validated in Phase 4 and passes its unit tests, but was not run again.

## F. Browsers (live)

Selenium Chrome, Firefox and Edge, and Playwright Chromium, Firefox and WebKit: 45 of 45 checks, covering downloads,
video, console and redacted network logs, throttling, offline, live view, traces and blocked metadata addresses. The
six browser E2E tests pass over HTTPS, after a test with a fixed `ws://` address was corrected.

## G. Warm pool and downloads (live)

A prepared browser is ready in 0.04 s (median) instead of 6.2 s. It is never shared between organizations and is off by
default. Each one reserves 2 GB. Fixed: browsers stayed for up to an hour after the pool was made smaller or
turned off. Downloaded files arrived unchanged and needed authorization.

## H. HTTPS

Live, with a certificate from Caddy's private authority: redirect from HTTP, HSTS, CSP and other headers, secure
cookies, WebSockets for browser view, Android and Playwright, Selenium and Appium, uploads up to the limits.

**Not validated: a publicly trusted certificate.** That needs a real domain.

Fixed: nginx refused uploads that the API allows.

## I. Transport between control plane and nodes

Each node creates its own certificate and reports its fingerprint over its authenticated connection. The control plane
accepts only that certificate. Rotation keeps the old and new one valid for a moment; revocation removes both. Inside
TLS, every call also carries the session's own secret. This avoids running a certificate authority, which client
certificates would need. Details: [deployment.md](deployment.md#traffic-between-the-control-plane-and-nodes).

## J. Evidence encryption

Each file has its own random key, wrapped by the installation's key; content is sealed in 64 KB pieces with
AES-256-GCM and bound to its session and file. Live: files are unreadable on disk, a key change moved all 372 files,
an old unencrypted file was converted, and a restored backup was readable. It does not protect against someone who
controls the API host. Details: [deployment.md](deployment.md#evidence-encryption).

## K. Load and recovery

Targets were written down first: [phase-5.1-load-targets.md](phase-5.1-load-targets.md).

| # | Measurement | Target | Result |
|---|---|---|---|
| 1 | Start, 3 at a time, 9 Chrome sessions | median < 15 s, max < 30 s | 9.2 s, 18.5 s |
| 2 | 16 requested at once | all complete within the queue limit | all, in 108 s; ready after 42 s (median), 97 s (slowest) |
| 3 | Oversubscription | none | none; peak 5 sessions, 10 GB reserved |
| 4 | Fairness | second person's first before the first person's fifth | **failed at first** (behind all 8); after the fix, 21 s against 58 s |
| 5 | API, 30 clients during 2 | 95% < 250 ms, no errors | 100 requests/s; 127 ms; none |
| 6 | Evidence, 4 × 60 MB, encrypted | ≥ 20 MB/s, memory < +150 MB | 101–134 MB/s up, 68–154 MB/s down; +21 MB at most |
| 7 | Android start | < 120 s | 37 s |
| 8 | API restart | < 60 s | running browser usable after 2.9 s |
| 8 | Database restart, and outage | < 60 s | 0.7 s; 3.7 s after an outage, session kept |
| 8 | Node lost with a session | noticed after about 60 s, nothing left | ended after 53 s; container removed 3 s after the node returned |
| 8 | Node lost while starting one | not stuck | moved to the other node, ready after 72 s |

No session was stuck and no container was left. The slowest of the 16 was close to the 120 s queue limit: on a machine
this size, a bigger burst would time out. Not measured: several physical hosts, several real emulators at once, or days of
constant load.

## L. Internal security review

This was a review by the developer's tooling, **not an external penetration test**. No critical or high findings are open.

**Fixed**

| Severity | Finding |
|---|---|
| High | Traffic from the control plane to nodes, including session secrets, was unencrypted (matters for nodes on other hosts) |
| Medium | Node uploads were held in memory before the sender was checked: a way to exhaust memory |
| Medium | Evidence was stored unencrypted |
| Medium | The production-secrets script wrote outside the installation under Windows PowerShell 5.1 |
| Medium | The GitHub Actions example put a branch name into a shell script |
| Medium | A node could point the control plane at link-local (cloud metadata) addresses; these are now refused, as are redirects |
| Low | API, database, dashboard, agent and Caddy containers ran without `no-new-privileges`; the API kept capabilities it does not need |
| Low | One person could occupy a project's queue |

**Open**

| Severity | Finding | What to do |
|---|---|---|
| Medium | The node agent controls Docker, which equals root on its host | Use hosts dedicated to CrossLab |
| Medium | An agent run outside Compose does not filter its browsers' network access | Use the container setup, or a firewall |
| Low | A running session's internal secret is in the database in clear | Protect the database; it is useless once the session ends |
| Low | Session tokens are part of WebDriver URLs | HTTPS; mask them in CI, as the example does |
| Low | Images and CI actions are pinned by version, not by digest | Pin digests before a general release |
| Low | No second factor or single sign-on | Planned decision for a general release |
| Low | The bundled agent talks HTTP to the API inside the private Compose network | None needed on one host |
| Informational | Uploaded APKs and evidence are not scanned for malware | They run only in disposable emulators |

Checked without findings: passwords, refresh rotation, CSRF, CORS, roles on every endpoint, tenant filters, key scopes,
viewer tickets, MCP tools, rate limits, log contents and container environments (no secrets), and known vulnerabilities in
NuGet and npm packages (none). Container images were not scanned for operating-system vulnerabilities.

## M. Dashboard (live, production CSP)

35 checks from the first account to a phone-sized screen, and 7 for Android, all pass without a script or CSP
error. Fixed: people who may only view a session saw buttons that failed; sessions, runs, reservations and
"New session" now follow permissions. "New Android session" opened a Chrome form when there was no emulator.

## N. CI and clean installation

- An empty copy was installed following [the guide](deployment.md#clean-installation-step-by-step): secrets,
  start, migrations, first account, nodes, browser and Android sessions, automation, evidence, backup, restore.
- Backup restored into a new installation: 123 sessions; all 121 evidence files match their hashes.
- Upgrade: a database and evidence made by the Phase 5 image were migrated. Sign-in, key, session and evidence kept working.
- The steps of the user's GitHub Actions example were run in a clean container, with a hostile branch name.
- Windows and Linux builds and tests pass. The Linux run found free disk space missing on new Linux nodes, which would
  have failed CI; fixed.
- **GitHub-hosted CI is pending**: it needs a push.

## O. Tests

| Suite | Result |
|---|---|
| Unit | 441 of 441 on Windows and Linux |
| Integration | 124 of 124 on Windows and Linux |
| Dashboard | 48 of 48; type check and build pass |
| Browser E2E | 6 of 6 |
| Android E2E | 3 of 3 |

The last Linux integration run was before the fix for disk space and the container hardening; neither changes the API's code.

## P. Blockers

None for a controlled beta. For a public one: a domain for a trusted certificate, and a push for CI.

## Q. Remaining risks

- Nodes have only been tested on the same physical machine as the control plane.
- One API instance; there is no failover. Losing the evidence key loses the evidence.
- Android on Windows was last run in Phase 4.
- A new installation should be sized by memory: 2 GB per browser.

## R. Recommendation

**Ready for a controlled beta** with known users on infrastructure you control. Before a public beta: run CI on GitHub, deploy
with a public certificate, run a node on a second machine, and scan the images. Before a general release: an external
security review.

## S. Git

- Branch `feature/phase-5`, base commit `5fcd61b`. Phase 5 and 5.1 are one commit on top of it.
- Not part of that commit: `web/site/` and `.github/workflows/pages.yml`, a separate website.
- Kept as they were: `stash@{0}`, `.env`,
  `src/ControlPlane/CrossLab.Api/artifacts`.
- New migration: `20261221062629_GatewayPins`. It only adds; it was tested on disposable databases.
