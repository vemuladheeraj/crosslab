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

- Random (version 4) session ids; a 256-bit access token per session, stored only as a hash, is required for WebDriver and Playwright WebSocket access.
- Live view needs a signed ticket that expires after 5 minutes, plus a per-session VNC password.
- Containers run without privileges, with all capabilities dropped, `no-new-privileges`, CPU, memory and process limits, no host mounts and no Docker socket.
- Each session has its own network. Selenium and VNC require per-session passwords. Published ports bind to `127.0.0.1`.
- The node gateway accepts only requests carrying the session's runtime secret. Selenium admin endpoints are not forwarded.
- Evidence is stored locally on disk, served as a download with `nosniff`, is size-limited (`MaxSizeBytes` / `MaxVideoSizeBytes`) and expires.
- nginx keeps access logs off for `/api/` and `/pw/` so viewer tickets and query tokens are not logged.
- The API refuses unknown host names, which blocks DNS rebinding and browser requests by IP.
- **Egress filtering** (Compose stack): each session network has no route out, not even to the Docker host, and cannot look up external names. The only exit is `egress-proxy`, which refuses private, loopback, link-local (cloud metadata) and reserved addresses, checked after name resolution. Traffic that is not HTTP or HTTPS through the proxy (including UDP and WebRTC media) goes nowhere. Hosts listed in `CROSSLAB_EGRESS_ALLOW` are reachable on every port by every session.

### Limits you must know

- **No user authentication.** Anyone who can reach the API can create, list, watch, stop and download every session. A viewer ticket is issued to whoever asks. Keep ports on `127.0.0.1` or behind an authenticating proxy.
- **Egress filtering depends on the node's configuration.** It is on in the Compose stack (see below). A natively run agent does not filter: its browsers can reach your LAN, cloud metadata addresses and services on the Docker host.
- **Filtering is not isolation from the internet.** Tested pages can reach any public address and port, including your own public IP, and can send data out.
- **The node agent controls Docker**, which is equivalent to root on that host.
- **Plain HTTP** between clients, control plane and nodes. Terminate TLS before using another machine.
- The runtime secret of a live session is in the database in clear text.
- Evidence may contain whatever the tested pages showed or logged.
- Change the default registration token and database password outside local development.
- Session images are third-party (Selenium). Keep the pinned tags updated.
