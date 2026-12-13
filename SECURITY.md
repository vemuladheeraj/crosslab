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

## Current security model (Phase 1)

CrossLab is early software. Know these limits before you deploy it:

- **No user authentication yet.** The dashboard and read endpoints (`GET /api/v1/nodes`) are open. Run CrossLab only on a trusted network, or behind a reverse proxy that adds authentication. The default Docker Compose file binds ports to `127.0.0.1` for this reason.
- **Node registration** requires a shared registration token (`Nodes:RegistrationToken`). The development default is public; always set your own long random value outside local development.
- **Node heartbeats** use a per-node 256-bit secret issued at registration. The control plane stores only its SHA-256 hash. The agent stores the secret in a local state file (owner-only permissions on Linux/macOS; under the user profile on Windows, DPAPI protection is planned).
- **Transport**: the defaults use plain HTTP for local development. Put TLS in front of the API (reverse proxy or Kestrel certificates) for any remote node.
- Future phases run browsers and emulators that load untrusted web content and APKs. Treat execution nodes as untrusted, disposable machines.
