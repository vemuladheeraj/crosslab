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

## Implemented but not tested

- Node agent running natively on Windows (`PublishedPort` connectivity) or as a Windows Service
- A node on a separate machine
- Artifact retention over real time
- The Linux-node `docker run` instructions

## Planned

Edge, Playwright, video, Android and Appium, user authentication, TLS between control plane and nodes, egress filtering for natively run agents, S3-compatible artifact storage, node draining.

## Known limitations

- No user accounts: anyone who can reach the API can see, watch and stop every session.
- Browser containers of a natively run agent have unrestricted network access (see [SECURITY.md](../SECURITY.md)).
- One API instance only (scheduling and viewer tickets are in-process).
- A queued session waits at most 2 minutes by default.
- A session that times out keeps its history and container log, but no final screenshot.
- Docker's default address pools limit how many session networks can exist at once (about 30).
