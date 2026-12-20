# What is implemented and what was tested

Last verified 2026-12-13 on Windows 11 with Docker Desktop (Linux containers, engine 29.10.1).

## Implemented and tested

- Chrome and Firefox sessions in per-session containers, driven by C# Selenium through `/wd/hub`
- Isolation between two clients' sessions
- Live view over the gateway (RFB handshake in tests; browsing by hand checked with Chrome)
- Screenshots, Chrome console log, container log, metadata, checksums, download
- Stop, repeated stop, expiry, container and network removal
- Egress filtering in the Compose stack: public sites load; a private address and direct connections are refused (browser test with Chrome; Firefox checked against a prototype); the allow list and host bridge isolation were checked by hand on Docker Desktop
- API restart, agent restart, lost agent and lost control plane
- Containerised Linux node agent

## Implemented but not yet E2E-tested with real containers

- Microsoft Edge (`selenium/standalone-edge:4.55.0-20261212`) sessions
- Playwright remote server containers (`mcr.microsoft.com/playwright:v1.66.0-noble`) and `/pw/{sessionId}` WebSocket gateway
- Session video recording sidecar (`selenium/video:ffmpeg-9.0.3-20261212`) and binary artifact upload
- Node agent running natively on Windows (`PublishedPort` connectivity) or as a Windows Service
- A node on a separate machine
- The Linux-node `docker run` instructions

## Implemented and unit/integration tested (Phase 2 gaps & Phase 3)

- Final screenshot, browser log, and metadata capture when a live session times out
- Node draining (`POST /api/v1/nodes/{id}/drain` and `/undrain`) and dashboard Drain/Resume button
- Artifact retention (`ArtifactService.ApplyRetentionAsync`) and `LocalArtifactStore`
- Test run history (`POST/GET /api/v1/runs`, `/runs/{id}/complete`), session tagging/filtering, and dashboard Runs pages
- Client and node binary artifact uploads (`Video`, `PlaywrightTrace`)

## Planned

Android and Appium, user authentication, TLS between control plane and nodes, egress filtering for natively run agents.

## Known limitations

- No user accounts: anyone who can reach the API can see, watch and stop every session.
- Browser containers of a natively run agent have unrestricted network access (see [SECURITY.md](../SECURITY.md)).
- One API instance only (scheduling and viewer tickets are in-process).
- A queued session waits at most 2 minutes by default.
- Docker's default address pools limit how many session networks can exist at once (about 30).
