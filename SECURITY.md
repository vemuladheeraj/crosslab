# Security Policy

## Supported versions

CrossLab is a beta. The latest release and the latest commit on `main` receive security fixes.

## Reporting a vulnerability

**Please do not open a public issue for security problems.**

Report vulnerabilities privately through GitHub's **Report a vulnerability** button on the repository's Security tab (private vulnerability reporting). Include:

- what the issue is and its impact,
- steps to reproduce or a proof of concept,
- the affected version or commit.

We aim to acknowledge reports within 5 working days and to agree on a disclosure timeline with you.

## Current security model

CrossLab is a self-hosted, multi-user platform. It is built for a trusted organization's own
infrastructure, with HTTPS in front (see [docs/deployment.md](docs/deployment.md)). It has not had an
external security audit.

### Identity and access

- Passwords are hashed with ASP.NET Core Identity's PBKDF2 hasher; accounts lock after 5 failures
  (doubling up to 15 minutes) and sign-in endpoints are rate-limited per address.
- Access and refresh tokens are random 256-bit values stored only as SHA-256 hashes. Access tokens last
  15 minutes; refresh tokens rotate on every use, and reusing an old one revokes the whole sign-in.
- Dashboard cookies are HttpOnly, SameSite=Strict, Secure behind HTTPS, and need the CSRF header.
- API keys (`clk_...`) are hashed, scoped, optionally limited to a project, expire, and can be revoked. A
  key never has more rights than its creator's role. Keys cannot manage accounts or organizations.
- Roles Owner, Admin, Developer, Tester and Viewer are enforced on the server for every endpoint; an
  endpoint without an access rule is refused (fail closed).
- Every query is filtered by organization. Data of another organization is reported as not found.
  Automated tests cover cross-tenant access to sessions, artifacts, runs, nodes, keys, reservations,
  projects, audit events, MCP tools and live-view tickets.
- Security-relevant actions, and every MCP tool call, are written to the organization's audit log.

### Sessions and nodes

- A session's WebDriver, Playwright and Appium access needs that session's 256-bit token (stored hashed).
- Live views (VNC and Android) need a signed ticket that expires after 5 minutes and names its purpose;
  Android control tickets are issued only to people who may control the session.
- Android input is a fixed set of operations, validated on both API and node; text is ASCII and length
  limited; device settings use allow-listed values. No raw ADB, emulator console or gRPC is exposed.
- Nodes pair with a one-time code or the registration token and then use their own secret, stored hashed,
  rotated on request and revocable. The node gateway accepts only requests carrying a session's runtime key.
- Traffic from the control plane to nodes uses TLS with a certificate pinned per node (Compose stack; other
  nodes when their gateway is `https://`). The production overlay gives no sessions to nodes without it.
- Evidence files are encrypted with AES-256-GCM when a key is configured, as the production overlay does.
- Containers run unprivileged, with all capabilities dropped, `no-new-privileges`, resource limits, no
  host mounts and no Docker socket, each on its own network.
- **Egress filtering** (Compose stack): session networks have no route out except `egress-proxy`, which
  refuses private, loopback, link-local and reserved addresses after name resolution.
- Evidence is downloaded with `nosniff` and `Content-Disposition: attachment`, size-limited and expires.
  Network logs keep header values only for an allow-list of harmless headers and redact query values.

### Installation, clients and extensions

- `crosslab setup` makes every secret with the system's random generator and never prints one. The installers check SHA-256 checksums; programs and
  packages are not signed.
- The command line stores its login encrypted for the Windows account, or in a file that only you can read. The SDKs leave keys and session
  addresses out of errors and printed objects.
- The dashboard's API reference uses your sign-in cookie. It never shows, asks for or stores a key.
- Extensions are JSON manifests that only the operator can install. CrossLab loads no code from them. Webhooks are signed, need HTTPS by default, and
  carry no credentials.
- Test reports are parsed without external entities or DTDs, and are limited in size.
- The support bundle needs the permission `organization:manage`, is audited, and leaves out secrets, session addresses and evidence.

### Limits you must know

- **The node agent controls Docker**, which is equivalent to root on that host. Run it on hosts dedicated
  to CrossLab.
- **Egress filtering depends on the node's configuration.** A natively run agent does not filter: its
  browsers can reach your LAN and cloud metadata addresses.
- **Filtering is not isolation from the internet.** Tested pages can reach any public address.
- Session tokens travel in WebDriver URLs (HTTP Basic). Use HTTPS outside a single machine.
- Mail is needed for password-reset and invitation emails; without it, admins share links by hand.
- **A natively run agent's gateway is plain HTTP on loopback by default.** Set it to `https://` when the
  control plane is on another host, and give the agent the control plane's `https://` address.
- **Evidence encryption does not protect against someone who controls the API host**, which holds the key.
  Without `Artifacts__EncryptionKey` evidence is stored unencrypted, and the API logs a warning.
- The runtime secret of a live session (used between API and node) is in the database in clear text
  while the session runs.
- Evidence may contain whatever the tested pages or apps showed or logged.
- Session images are third-party (Selenium, Playwright, Android SDK). Keep the pinned versions updated.
