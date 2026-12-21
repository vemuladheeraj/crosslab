# Architecture

CrossLab is a **control plane** plus a fleet of **execution nodes**.

```
                ┌──────────────────────────────────────────────┐
  Browser  ───▶ │ Dashboard (React, served by nginx or Vite)   │
                └───────────────┬──────────────────────────────┘
                                │ /api, /health (same origin)
                ┌───────────────▼──────────────────────────────┐
                │ Control plane: CrossLab.Api (ASP.NET Core)    │
                │   Application ─ Domain ─ Infrastructure       │
                └───────┬───────────────────────────▲──────────┘
                        │ EF Core                   │ register / heartbeat (HTTP)
                ┌───────▼───────┐          ┌────────┴─────────────────────────┐
                │  PostgreSQL   │          │ Node agent (.NET Worker)          │
                └───────────────┘          │  Windows / Linux / (macOS later)  │
                                           │  browser containers + gateway,   │
                                           │  Android emulators and Appium    │
                                           └──────────────────────────────────┘
```

## Control plane (modular monolith)

One deployable, split into projects with strict dependency direction:

| Project | Depends on | Responsibility |
|---|---|---|
| `CrossLab.Domain` | nothing | Entities and invariants (`ExecutionNode`, `BrowserSession`) |
| `CrossLab.Contracts` | nothing | Wire DTOs, routes and header names shared with agents and clients |
| `CrossLab.Application` | Domain, Contracts | Use cases (`NodeService`), options, repository abstractions |
| `CrossLab.Infrastructure` | Application | EF Core `CrossLabDbContext`, migrations, repositories, health checks |
| `CrossLab.Api` | Infrastructure | Minimal API endpoints, hosted services, composition root |

As features arrive (sessions, browser providers, Android devices, artifacts) they become new folders/modules inside these projects, or separate module projects when a boundary is clear. See [ADR 0001](adr/0001-modular-monolith.md).

## Node lifecycle

1. The agent starts and looks for its state file (`node-state.json`).
2. If none exists, it calls `POST /api/v1/nodes/register` with the shared registration token and host facts (OS, architecture, CPU, memory, capabilities). The control plane returns a node id and a one-time-visible node secret; it stores only the secret's hash.
3. The agent saves the id and secret, then calls `POST /api/v1/nodes/{id}/heartbeat` every `HeartbeatIntervalSeconds` with `Authorization: Bearer <secret>`.
4. `NodeLivenessMonitor` in the API marks nodes `Offline` when no heartbeat arrives within `OfflineAfterSeconds`. The next heartbeat brings them back `Online`.
5. If the control plane answers `401` or `404` (secret rotated, node deleted, database reset), the agent clears its state and registers again. Registering an existing node name rotates the secret and keeps the id.

Node states: `Online`, `Offline`, `Draining` (finishes its sessions and gets no new ones) and `Revoked`.

## Clients

The dashboard, the `crosslab` command, the SDKs and the MCP tools use the same services and permission checks. The OpenAPI document is generated from the
endpoints and committed as `docs/api/openapi.v1.json`; `sdk/generate.mjs` makes the TypeScript and Python types from it. The .NET SDK uses
`CrossLab.Contracts` directly. Tests fail when any of them no longer match.

`crosslab setup` writes the same Compose files that a checkout uses. They are embedded in the program.

## Dashboard

A Vite single-page app. In development Vite proxies `/api` and `/health` to the API; in Docker nginx does the same, so the browser only talks to one origin and no CORS configuration is needed.

## Browser sessions

```
 Selenium test ──/wd/hub──┐
 Dashboard viewer ──ws────┤
                  ┌───────▼────────┐  session key  ┌──────────────┐  per-session  ┌───────────────────┐
                  │ Control plane  │ ────────────▶ │ Node gateway │ ────────────▶ │ Selenium container │
                  └───────▲────────┘               └──────▲───────┘   password    └───────────────────┘
                          └────── sessions/sync (agent polls) ─┘
```

- `SessionCoordinator` allocates nodes, applies timeouts, handles lost nodes and collects live evidence.
- `NodeSessionSyncService` applies node reports and returns desired state ([ADR 0002](adr/0002-node-session-sync.md)).
- `IBrowserRuntime` hides how a node hosts a browser; `DockerBrowserRuntime` is the only implementation.
- `IArtifactStore` stores evidence on local disk and can be replaced by object storage.
- Traffic is described in [ADR 0003](adr/0003-session-gateway.md).

Database tables added in Phase 2: `browser_sessions`, `session_events`, `session_artifacts`, and `execution_nodes.gateway_url`.
