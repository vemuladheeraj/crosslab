# What is implemented and what was tested

Last verified 2026-12-20 on Windows 11 with Docker Desktop (Linux containers, engine 29.10.1).

## Implemented and tested

- Chrome and Firefox sessions in per-session containers, driven by C# Selenium through `/wd/hub`
- Isolation between two clients' sessions
- Live view over the gateway (RFB handshake in tests; browsing by hand checked with Chrome)
- Screenshots, Chrome console log, container log, metadata, checksums, download
- Stop, repeated stop, expiry, container and network removal
- Egress filtering in the Compose stack: public sites load; a private address and direct connections are refused (browser test with Chrome; Firefox checked against a prototype); the allow list and host bridge isolation were checked by hand on Docker Desktop
- API restart, agent restart, lost agent and lost control plane
- Containerised Linux node agent
- Microsoft Edge sessions, Playwright Chromium and Firefox through `/pw/{sessionId}`, session video and trace upload (checked by script against real containers on 2026-12-20; the permanent E2E suite covers Chrome and Firefox)

## Implemented but not yet E2E-tested with real containers

- Node agent running natively on Windows (`PublishedPort` connectivity) or as a Windows Service
- A node on a separate machine
- The Linux-node `docker run` instructions

## Implemented and unit/integration tested (Phase 2 gaps & Phase 3)

- Final screenshot, browser log, and metadata capture when a live session times out
- Node draining (`POST /api/v1/nodes/{id}/drain` and `/undrain`) and dashboard Drain/Resume button
- Artifact retention (`ArtifactService.ApplyRetentionAsync`) and `LocalArtifactStore`
- Test run history (`POST/GET /api/v1/runs`, `/runs/{id}/complete`), session tagging/filtering, and dashboard Runs pages
- Client and node binary artifact uploads (`Video`, `PlaywrightTrace`)

## Implemented and tested (Phase 4 — Android & Appium)

- Android host capability discovery, AVD inventory/creation, emulator lifecycle, boot readiness, health monitoring, and session cleanup (live-validated on Windows WHPX and WSL2 Ubuntu 24.04 KVM)
- Appium server (`4.1.0`) and UiAutomator2 driver (`10.8.5`) discovery, loopback server lifecycle, managed UiAutomator2 sessions, private `systemPort` allocation, and two-hop YARP `/wd/hub` gateway with HTTP Basic auth and blocking of admin and host-level commands (live-validated on Windows and WSL2 Ubuntu 24.04)
- APK upload/validation/install, app inspect/launch/terminate/uninstall, `Appium.WebDriver 9.1.0` C# sample (`com.crosslab.demo`), Appium/ADB screenshots, bounded redacted Logcat, and `screenrecord` MP4 capture with ordered cleanup (live-validated on Windows and WSL2 Ubuntu 24.04; ATD images need drawing switched on for visual evidence)
- React dashboard Android node status pills and live Android session controls (`Take screenshot`, `Capture Logcat`, `Start/Stop recording`, `Android apps` panel)

## Pending / Deferred

- Android live screen streaming & interactive remote control (deferred; requires dedicated Node Agent streaming bridge behind signed viewer tickets)
- Native Windows browser node agent (`PublishedPort` connectivity) and remote multi-machine fleet

## Planned

User authentication and roles, TLS between control plane and nodes, egress filtering for natively run agents, multi-instance API support.

## Known limitations

- No user accounts: anyone who can reach the API can see, watch and stop every session.
- Browser containers of a natively run agent have unrestricted network access (see [SECURITY.md](../SECURITY.md)).
- One API instance only (scheduling and viewer tickets are in-process).
- A queued session waits at most 2 minutes by default.
- Docker's default address pools limit how many session networks can exist at once (about 30).
