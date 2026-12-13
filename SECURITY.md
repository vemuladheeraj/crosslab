# Security Policy

## Supported versions

CrossLab is pre-1.0. Only the latest commit on `main` receives security fixes.

## Reporting a vulnerability

**Please do not open a public issue for security problems.**

Report vulnerabilities privately through GitHub's **Report a vulnerability** button on the repository's Security tab (private vulnerability reporting). Include:

- what the issue is and its impact,
- steps to reproduce or a proof of concept,
- the affected version or commit.

We aim to acknowledge reports within 5 working days and to agree on a disclosure timeline with you.

## Current security model (Phase 2)

**CrossLab is for trusted local development. It is not safe multi-user or internet-facing infrastructure.**

### What protects sessions

- Random (version 4) session ids; a 256-bit access token per session, stored only as a hash, is required for WebDriver.
- Live view needs a signed ticket that expires after 5 minutes, plus a per-session VNC password.
- Containers run without privileges, with all capabilities dropped, `no-new-privileges`, CPU, memory and process limits, no host mounts and no Docker socket.
- Each session has its own network. Selenium and VNC require per-session passwords. Published ports bind to `127.0.0.1`.
- The node gateway accepts only requests carrying the session's runtime secret. Selenium admin endpoints are not forwarded.
- Evidence is served as a download with `nosniff`, is size-limited and expires.
- The API refuses unknown host names, which blocks DNS rebinding and browser requests by IP.

### Limits you must know

- **No user authentication.** Anyone who can reach the API can create, list, watch, stop and download every session. A viewer ticket is issued to whoever asks. Keep ports on `127.0.0.1` or behind an authenticating proxy.
- **Session browsers have open network access.** A tested page can reach the internet, your LAN, cloud metadata addresses and services listening on the Docker host (on Docker Desktop also those bound to the host's loopback, by IP). Name-based shortcuts are blackholed, but that is not a firewall. Do not load untrusted pages on a network with sensitive services. Mitigation: run nodes on a disposable, segmented machine and filter egress in the host firewall (`DOCKER-USER` chain on Linux).
- **The node agent controls Docker**, which is equivalent to root on that host.
- **Plain HTTP** between clients, control plane and nodes. Terminate TLS before using another machine.
- The runtime secret of a live session is in the database in clear text.
- Evidence may contain whatever the tested pages showed or logged.
- Change the default registration token and database password outside local development.
- Session images are third-party (Selenium). Keep the pinned tags updated.
