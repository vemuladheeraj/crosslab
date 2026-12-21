# Phase 5 implementation checklist

Working document for branch `feature/phase-5`. The final status, test counts and gaps are in
[phase-5-report.md](phase-5-report.md).

## Workstreams

- [x] **5.1 Identity and tenancy**: accounts, sign-in with rotating refresh tokens, lockout, password reset,
  profile, organizations, invitations, ownership transfer, roles enforced on every endpoint (fail closed),
  projects, scoped API keys, audit log, tenant filters with cross-tenant tests. Migration `IdentityAndFleet`
  backfills existing data into a default organization and project.
- [x] **5.2 Nodes and scheduling**: pairing codes, node secrets with rotation and revocation, drain,
  maintenance, host usage in heartbeats, fleet overview, scheduling by capability, resources, limits,
  reservations and fairness, requeue of orphaned sessions, warm pool (off by default).
- [x] **5.3 Browser farm**: Playwright WebKit, network capture with redaction, throttling profiles, browser
  console logs for Edge, downloads as evidence, per-organization and per-project limits.
- [x] **5.4 Android**: H.264 live view with PNG fallback, touch, keys, text, rotation, view and control
  tickets, viewer limits; device facts and settings (network, location, time zone, app language); UI
  hierarchy; Android TV D-pad.
- [x] **5.5 Developer access**: `crosslab` CLI, API keys in samples and E2E, GitHub Actions example, MCP server.
- [x] **5.6 Diagnostics**: documented in [diagnostics.md](diagnostics.md), with what is deliberately not built.
- [x] **5.7 Security and operations**: secure headers in nginx, metrics, JSON logs, secrets from files,
  production Compose with HTTPS, backup and restore scripts, retention, [deployment.md](deployment.md).
- [x] **Dashboard**: sign-in, setup, invitations, organization switcher, pages for nodes, devices,
  reservations, artifacts, projects, team, API keys, audit log, settings, organizations.
- [x] **Regression and live validation**: see the report.
