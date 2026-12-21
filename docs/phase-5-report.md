# Phase 5 delivery report

> **Corrected in Phase 5.1.** See [phase-5.1-report.md](phase-5.1-report.md) for the current state; it replaces the gaps
> and the recommendation below.

Branch `feature/phase-5`, based on commit `5fcd61b` (Phase 4; merged into `main` as `ec5bc58`). Validated on 21 December 2026.
Nothing is committed or pushed.

Status words used in this report:

- **Live validated**: exercised against real browsers, containers or emulators on a running installation.
- **Integration tested**: exercised through the HTTP API in `WebApplicationFactory` with a real PostgreSQL database.
- **Unit tested**: exercised in isolation.
- **Config validated**: the configuration parses and renders (`docker compose config`), but was not run.
- **Deferred** / **Blocked**: not done, with the reason.

## A. Executive summary

Phase 5 turns CrossLab from a single-user tool into a multi-user, multi-tenant platform you can run for a team:

- **Accounts and tenancy.** People sign in with accounts; first-account setup is protected by a setup token. Work belongs to organizations and projects. Every API endpoint is guarded by a fail-closed permission check, and tenant data is separated by query filters and tested across tenants.
- **API keys for automation.** Keys are scoped, limited to their creator's own rights, and can be revoked. Selenium, Playwright and Appium clients keep their standard endpoints and only add a bearer header.
- **Fleet.** Nodes join with one-time pairing codes, carry their own rotating secrets, and can be revoked, drained or put into maintenance. The scheduler places sessions by capability, free resources, limits, reservations and fairness.
- **Browser farm.** Playwright WebKit, network capture with redaction, network throttling, Edge console logs and downloads as evidence.
- **Android.** Interactive live view (H.264 over WebSocket with a PNG fallback) with touch, keys, text and rotation, protected by short-lived, purpose-bound tickets. Also device facts and settings, and UI hierarchy capture.
- **Developer access.** The `crosslab` CLI, a GitHub Actions example, and an MCP server so AI agents can run sessions with a scoped key. None of these offer shell, raw ADB or host access.
- **Operations.** Prometheus metrics, JSON logs, secrets from files, security headers and CSP, a production Compose overlay with automatic HTTPS, tested backup and restore scripts, and deployment documentation.
- **Dashboard.** Sign-in, setup, invitations, an organization switcher, and pages for every new area.

It was validated live in an isolated Compose project (`crosslab-phase5-validation`) built from this branch, on its own ports and volumes, with a second, Android-capable node in WSL. Real Chrome, Firefox, Edge and WebKit sessions ran, and real Android emulators booted. The dashboard drove a live Android screen, and a tap made in the browser reached the app on the device. Backup and restore were tested end to end.

**Recommendation: ready for controlled testing, not yet for release** (see K).

## B. Feature implementation matrix

| Area | Requirement | Status | Notes |
| --- | --- | --- | --- |
| 5.1 | Accounts, sign-in, sign-out, refresh | Implemented, integration tested, live validated | Hashed opaque tokens: 15-minute access token; 14-day sliding / 30-day absolute refresh token, rotated with reuse detection. HttpOnly cookies plus a CSRF header for the dashboard, bearer tokens for tools. |
| 5.1 | First-account setup | Implemented, live validated | Needs the setup token (logged once, or from `Auth:SetupToken`). Done through the dashboard on the clean install. |
| 5.1 | Lockout, password policy, reset, change, profile, sign-in list | Implemented, integration tested | Lockout after 5 failures, 1 minute doubling to 15. Reset links are emailed through SMTP when configured, otherwise an admin creates a reset link. |
| 5.1 | Organizations, invitations, roles, ownership transfer | Implemented, integration tested | Roles: Owner, Admin, Developer, Tester, Viewer. Deleting an organization is **not** offered (deliberately; see J). |
| 5.1 | Projects and project membership | Implemented, integration tested | Members see only projects they were added to, unless their role grants all projects. |
| 5.1 | Scoped API keys | Implemented, integration tested, live validated | `clk_<prefix>_<secret>`, hashed. Scopes are intersected with the creator's current role. Optional expiry and project limit; revocable. |
| 5.1 | Server-side RBAC | Implemented, integration tested | Every endpoint declares `.Allow(...)` or `.Require(permission)`. Unmarked endpoints are refused by the middleware (fail closed), and a test enumerates all endpoints. |
| 5.1 | Tenant isolation | Implemented, integration tested, live validated | Query filters per organization and project. Tests cover sessions, runs, nodes, keys, audit, MCP and artifacts across tenants. Live: the E2E test "a client cannot reach another client's browser". |
| 5.1 | Audit log | Implemented, integration tested | Sign-ins, membership, keys, nodes, sessions and MCP tool calls; filterable in the dashboard. |
| 5.2 | Multiple nodes | Live validated | Two nodes worked at once: the Docker Linux agent (browsers) and a WSL agent (Android emulator). |
| 5.2 | Pairing codes, per-node secrets, rotation, revocation | Implemented, unit and integration tested | A revoked node cannot come back with the shared registration token (integration test). Revocation was not exercised live. |
| 5.2 | Drain, maintenance, health and usage | Implemented, integration tested, partly live | Usage (CPU, memory, disk, sessions) is shown live on the Overview and Nodes pages and in metrics. |
| 5.2 | Scheduling by capability and capacity, limits, reservations, fairness | Implemented, unit tested, live validated | Live: Android sessions went to the WSL node and browser sessions to the Docker node. Concurrent requests for one AVD were serialized (E2E). |
| 5.2 | Orphan requeue | Implemented, unit tested | |
| 5.2 | Warm pool | Implemented, unit tested | Off by default (`warm pool size 0`). Not live validated. |
| 5.3 | Selenium Chrome, Firefox, Edge | Live validated | E2E plus a manual Edge run. Edge gets `ms:loggingPrefs`, and its console log was captured. |
| 5.3 | Playwright Chromium, Firefox, WebKit | Implemented; WebKit live validated | WebKit was started via MCP and reached Ready in about 10 s on the validation stack. |
| 5.3 | Network capture with redaction | Implemented, unit tested, live validated (Edge) | Headers outside an allow-list and query values are redacted; bodies are never stored. Live: no cookie or authorization values in the log. |
| 5.3 | Network throttling profiles | Implemented, live validated (Edge) | Chromium engines only. `slow-3g` made example.com take 6.3 s. |
| 5.3 | Downloads as evidence | Implemented, unit tested | Not live validated. |
| 5.4 | Android sessions | Live validated | 3 of 3 Android E2E tests passed on real emulator boots (Android 16 ATD, x86_64, WSL). |
| 5.4 | Interactive live view and controls | Live validated | The dashboard decoded the H.264 stream at 1080×2400 under the production CSP. A browser tap reached the app ("Tapped 1 times"). The stream refuses calls with no ticket, a forged ticket, or anonymous ticket requests (401). |
| 5.4 | Device facts and settings, app install and launch, UI hierarchy | Implemented, integration tested, partly live | APK install and launch were live validated from the dashboard and API. |
| 5.4 | Appium on the live-validated Android node | Not exercised this phase | The WSL node ran with Appium off. Appium was live validated in Phase 4, and its code paths are unchanged apart from authorization. |
| 5.4 | Physical devices | Deferred | No hardware available. Emulator only. |
| 5.5 | CLI | Implemented, integration tested (13 cases), live validated | Login with a password or API key, whoami, environments, nodes, devices, sessions, artifacts, runs, keys. The token is protected with DPAPI on Windows and a 0600 file elsewhere. |
| 5.5 | CI/CD | Documented; flow validated locally | `docs/examples/github-actions.yml`. The repository CI was updated to use a setup token and key. It has **not run on GitHub**, because nothing was pushed. |
| 5.5 | MCP server | Implemented, integration tested (4 tests), live validated | 13 tools at `/mcp`, each gated by a permission and audited. No shell, ADB or file tools. Live: tools listed through the dashboard's nginx; WebKit started, waited for and stopped. |
| 5.6 | Diagnostics | Implemented in part; rest deferred, documented | Network logs, console logs, logcat, UI hierarchy, screenshots, video and container logs. **Deferred:** Android HTTPS MITM, Frida, WebView DevTools, raw ADB and BiDi/CDP passthrough (security reasons, see `docs/diagnostics.md`). |
| 5.7 | Security headers, CSP, rate limits, secure cookies | Implemented, live validated (headers), integration tested | |
| 5.7 | Metrics | Implemented, integration tested, live validated | `/metrics` is off unless `Metrics:Token` is set; bearer token compared in constant time. |
| 5.7 | Secrets from files | Implemented, config validated | Key-per-file from `/run/secrets` (or `SecretsDirectory`) for the API and agent. |
| 5.7 | Production overlay with HTTPS (Caddy) | Config validated | Not run: needs a public DNS name for certificates. |
| 5.7 | Backup and restore | Implemented, live validated | See H. |
| 6 | Dashboard pages | Implemented, live validated (sign-in, setup, Overview, API keys, session live view) | Other pages were type-checked, built and unit tested, but not every page was clicked through live. |
| 4 | Competitor assessment | Done | `docs/competitive-assessment.md`. |

## C. Architecture changes

The modular monolith and its layering are unchanged (Domain → Application → Infrastructure → Api; the agent depends only on Contracts). New pieces:

- **Domain**: `Identity` (User, SignIn, Organization, Membership, Invitation, Project, ApiKey, AuditEvent, roles and permissions) and `Reservations`. Nodes gain an organization, sharing, a secret with rotation, maintenance and revocation, and limits. Sessions gain an owner, project and network options.
- **Application**:
  - Identity: auth, passwords, invitations, organizations, members, projects, API keys, access resolution, account administration. `AccessContext` carries the caller, organization, role, projects and system scope.
  - `NodeAdminService` and `FleetService`.
  - The scheduler, with reservations, limits and fairness.
  - `WarmPool`, `NetworkLog` and retention.
  - The `Result` type for expected failures.
- **Infrastructure**: identity repositories, tenant query filters, `PasswordHasher`-based hashing, an SMTP sender, reservation and identity configurations, and the `IdentityAndFleet` migration.
- **API**:
  - `Access/`: the authentication handler for cookies, bearer tokens and API keys; the CSRF check; `AccessMiddleware` (fail closed); `.Allow` / `.Require` metadata.
  - Endpoints: `AuthEndpoints` (auth, profile, sign-ins, account admin) and `OrganizationEndpoints` (organization, members, invitations, projects, keys, reservations, audit, overview, devices, artifacts). Node administration lives in `NodeEndpoints`.
  - `MetricsEndpoints`, the `Mcp/` server, `SecurityHeadersMiddleware`, rate limits and `SetupTokenAnnouncer`.
- **Gateways**:
  - `/wd/hub` and `/pw/{id}` accept the session's own credentials as before, and now also require the caller's organization context when the session is created.
  - Viewer tickets are signed and purpose-bound (VNC, Android view, Android control).
  - The Android stream is a WebSocket proxied by the API: browsers never reach ADB, the emulator console or node ports.
- **Node agent**:
  - Pairing-code registration, secret rotation and usage figures in heartbeats.
  - The Android stream service (screenrecord H.264 and a PNG fallback) and input service.
  - Device facts and settings, UI hierarchy, and network capture and throttling for Chromium.
  - Secrets from files.
  - Session containers are labelled by node name, so two agents on one host never touch each other's containers.
- **CLI**: a new `src/Cli/CrossLab.Cli` (`crosslab`), which uses only Contracts.

## D. Database changes

Six migrations exist. Phase 5 adds one: **`20261220192617_IdentityAndFleet`**.

- **New tables:** users, sign-ins, organizations, memberships, invitations, projects, project members, API keys, audit events, reservations.
- **New columns:** on nodes, sessions and test runs.
- **Upgrade path:**
  - It creates a default organization and project first, then backfills every existing node, session, run and artifact into them.
  - It takes the node `Hold` from the old `Draining` flag.
  - It is forward only: no tables or columns are dropped.
- **Upgrade evidence:**
  - The integration test `UpgradeTests.Phase_4_data_moves_into_the_default_organization_and_project` applies the Phase 4 schema, inserts Phase 4 data, migrates, and checks the result.
  - The clean validation install applied all migrations to an empty database.
  - `dotnet ef migrations has-pending-model-changes` reports no pending changes (see G).
- The user's existing database was **not** migrated during this work.

## E. Dashboard changes

- **Sign-in and accounts:** sign-in, first-account setup (setup token), accepting an invitation (`#/invite/<token>`), password reset (`#/reset/<token>`), forgot password.
- **Navigation:** grouped and filtered by the caller's permissions, with an organization switcher and the user's name, role and sign-out.
- **Requests:** an automatic token refresh on 401, and the CSRF header on all requests.
- **Pages:**

  | Page | What it shows or does |
  | --- | --- |
  | Overview | Figures: running, queued, failed in 24 h, median start time, nodes online and reserved CPU, free Android devices, open runs. |
  | Sessions | |
  | Browsers | |
  | Android devices | |
  | Test runs | |
  | Artifacts | Filter by kind. |
  | Nodes | Health, usage, pairing code, drain, maintenance, rotate, revoke, limits. |
  | Reservations | |
  | Projects | |
  | Team members | Roles, remove, transfer ownership, invitations with copyable links. |
  | API keys | Scopes limited to your own rights; the key is shown once. |
  | Audit log | |
  | Settings | Organization settings and limits, profile, password, active sign-ins. |
  | Organizations | |

- **Android session page:** live view with touch, keys, text and rotation, an app install and launch panel, and device facts.

## F. Security review

- **Authentication:**
  - Passwords use the ASP.NET Core Identity hasher (PBKDF2).
  - Access and refresh tokens are random, hashed at rest, and short-lived; refresh tokens rotate, and reuse revokes the whole chain.
  - Cookies are HttpOnly, SameSite=Strict, and Secure in production.
  - State-changing cookie requests need the `X-CrossLab-Csrf` header, and cross-site fetch metadata is refused.
  - Credential endpoints are rate limited, and failed sign-ins lock the account.
- **Authorization:** permissions are checked on the server for every endpoint, and endpoints without a declaration are refused. API keys can never exceed their creator's current rights.
- **Tenant isolation:**
  - Query filters scope reads to the selected organization and the caller's projects.
  - Records of other tenants return 404, not 403.
  - Integration tests cover it, as does the live E2E cross-client test.
- **Nodes:**
  - Pairing codes are one-time and time-limited.
  - Each node has its own secret, hashed at rest and rotated with an overlap.
  - A revoked node cannot re-register with the shared token.
  - Node endpoints run in system scope only for that node's own sessions.
- **Gateways and streaming:**
  - WebDriver and Playwright traffic is authenticated with per-session credentials.
  - Viewer and Android stream access needs signed, expiring, purpose-bound tickets issued only to users who may view or control the session.
  - No ADB, emulator console, gRPC or node port is exposed to browsers.
  - Browser egress goes through the filtering proxy (E2E validated).
- **Artifacts:** downloads go through the API with the same tenant and project checks. Network logs hold no bodies, credentials or cookie values.
- **Agents (MCP):** a fixed tool list; no shell, filesystem, ADB, Frida or MITM; every call is permission checked and audited, with a 150 s time limit.
- **Headers:** CSP without inline scripts, `frame-ancestors 'none'`, nosniff, no-referrer, Permissions-Policy, COOP, and `server_tokens off`.
- **Remaining risks:**
  - Traffic between the API and the nodes is plain HTTP; run it on a private network or VPN.
  - A session's runtime secret sits in the database while the session runs.
  - Evidence can contain whatever the tested app shows.
  - Third-party browser and Playwright images are trusted as published.
  - There has been no external penetration test.
  - The HTTPS overlay has not run against real certificates.

## G. Test report

| Suite | Passed | Failed | Skipped | Blocked | Notes |
| --- | --- | --- | --- | --- | --- |
| Build (`CrossLab.slnx`, warnings as errors) | ✔ | 0 errors | | | 0 warnings |
| Unit tests | 435 | 0 | 0 | 0 | |
| Integration tests (real PostgreSQL) | 102 | 0 | 0 | 0 | Includes identity, tenant isolation, upgrade, CLI (13 cases), MCP (4), metrics (2). |
| Dashboard (vitest) | 47 | 0 | 0 | 0 | Typecheck clean; production build passes. |
| Browser E2E (real containers) | 6 | 0 | 0 | 0 | Chrome, Firefox, viewer, egress filter, expiry, cross-client isolation. |
| Android E2E (real emulator) | 3 | 0 | 0 | 0 | Second run with an Android node attached; skipped in the first run, which had no Android node. |
| Migrations | ✔ | | | | `has-pending-model-changes`: no changes since the last migration. |
| Linux validation | ✔ | | | | The API, dashboard and browser agent in Linux containers; the Android agent on Ubuntu 24.04 in WSL. |
| Security checks | ✔ | | | | Integration tests for RBAC, CSRF, lockout, key scopes and tenants. Live: 401s on anonymous API, stream, forged ticket and metrics calls. |

## H. Live validation

The validation stack was a separate Compose project, `crosslab-phase5-validation`:

- API on 127.0.0.1:55580 and dashboard on 127.0.0.1:55581; Postgres not published.
- Its own volumes, node name and egress proxy, and random tokens.
- The existing `crosslab` stack was left running and untouched.

| What | Against | Result |
| --- | --- | --- |
| Clean install, first account via dashboard, API key via dashboard | Fresh database | Passed |
| Selenium Chrome, Firefox | Real browser containers | Passed (E2E) |
| Selenium Edge with network capture and `slow-3g` | Real container | Passed: console log, network log (redacted), screenshot, container log |
| Playwright WebKit via MCP | Real container | Ready in about 10 s, stopped cleanly |
| Viewer, expiry, cleanup, egress filtering, cross-client isolation | Real containers | Passed (E2E) |
| Android boot, artifacts, cleanup, AVD serialization, input validation | Real emulator (Android 16 ATD) | Passed (E2E) |
| Android live view and touch from the dashboard | Real emulator, real browser | Passed: frames decoded; a tap reached the app |
| Stream access without or with a forged ticket | Live API | 401 |
| CLI: login, whoami, environments, node diagnosis, sessions, artifacts | Live API | Passed |
| MCP over the dashboard's nginx | Live API | Passed |
| `/metrics` with and without token | Live API | 200 / 401 |
| Security headers and CSP | Live dashboard | Present; the dashboard works under them |
| Backup, then restore with `-Force` | Validation project | Passed: row counts match the dump; all 8 restored artifacts download byte-identical; account and key still work |
| Appium sessions | | Not exercised this phase (validated in Phase 4) |
| Physical devices, HTTPS with real certificates, GitHub-hosted CI | | Not available |

Live validation found these bugs, all fixed with tests where the behaviour is testable:

- MCP `wait_for_session` reread a cached record and never saw state changes.
- The API keys page showed `clk_clk_…`.
- The CLI did not accept `crosslab artifacts <id>`.
- The backup and restore scripts failed in Windows PowerShell 5.1 when their output was redirected, and could not take an env file.
- The diagnostics wording on header redaction was inexact.

## I. Operational documentation

New:

- `docs/deployment.md`: production Compose, settings, proxies, monitoring, retention, backup and restore, migrations.
- `deploy/compose.production.yml`, `deploy/Caddyfile`.
- `scripts/new-production-secrets.ps1`, `scripts/backup.ps1`, `scripts/restore.ps1`.
- `docs/cli.md`, `docs/mcp.md`, `docs/diagnostics.md`, `docs/examples/github-actions.yml`.
- `docs/competitive-assessment.md`, `docs/phase-5-progress.md`, this report.

Updated:

- `SECURITY.md` (Phase 5 model and limits).
- `docs/selenium-csharp.md` and `docs/playwright.md` (API keys).
- `.env.example`, `docker-compose.yml`, `deploy/docker/nginx.conf`, `.github/workflows/ci.yml`.

## J. Remaining gaps

1. Physical Android devices are not supported (emulators only).
2. Diagnostics: Android HTTPS interception, Frida, WebView DevTools, and raw CDP/BiDi passthrough are deliberately not built.
3. The production HTTPS overlay has not run with real certificates.
4. The CI workflow changes have not run on GitHub.
5. Appium was not re-validated live in Phase 5.
6. Live validation did not cover the warm pool, downloads evidence, node revocation and secret rotation, or the multi-user invitation flow. These are covered by unit or integration tests only.
7. Organizations cannot be deleted (there is no safe cascade for running sessions and evidence yet).
8. Encryption: API-to-node traffic is plain HTTP, and evidence is not encrypted at rest.
9. The CLI is not published to a package feed; it is built from source.
10. There has been no external security review or load test.

## K. Release recommendation

**Ready for controlled testing.** Most Definition of Done items were met. Appium, fleet and team flows, downloads and the warm pool had not been validated live, and these two were partial:

- Item 14 (CI/CD): documented and validated locally, but not run on GitHub.
- Item 16 (production security): implemented; the HTTPS overlay is config-validated only.

Build, unit, integration, dashboard and E2E suites pass. Interactive Android streaming works securely on a real emulator. Before a general release:

- run the CI pipeline on GitHub;
- deploy the production overlay with real certificates;
- re-validate Appium and a multi-user team flow live;
- have the security model reviewed externally.

## L. Git status

- **Branch:** `feature/phase-5` (from commit `5fcd61b`).
- **Changes:** about 100 tracked files modified (`git diff --stat`), plus new files and folders: the CLI, identity and operations code, the MCP server, the migration, scripts, deploy files and docs.
- **Preserved, untouched:**
  - the untracked `web/site/`;
  - `stash@{0}`;
  - `.env`;
  - `src/ControlPlane/CrossLab.Api/artifacts`;
  - the running `crosslab` Compose stack and its volumes.
- **Commits:** none were created.
- **Pushed:** nothing.
