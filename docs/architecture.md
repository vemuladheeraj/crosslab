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
                                           │  later: Selenium Grid, Playwright,│
                                           │  Android Emulator, Appium         │
                                           └──────────────────────────────────┘
```

## Control plane (modular monolith)

One deployable, split into projects with strict dependency direction:

| Project | Depends on | Responsibility |
|---|---|---|
| `CrossLab.Domain` | nothing | Entities and invariants (`ExecutionNode`, `NodeStatus`) |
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

Node states: `Online`, `Offline`, `Draining` (reserved for scheduling in Phase 2).

## Dashboard

A Vite single-page app. In development Vite proxies `/api` and `/health` to the API; in Docker nginx does the same, so the browser only talks to one origin and no CORS configuration is needed.

## What comes next

Phase 2 adds sessions and the first runtime provider (Selenium Grid in Docker for Chrome/Firefox/Edge), a WebDriver-compatible endpoint so existing C# Selenium tests only change their URL, and noVNC for live viewing. See [roadmap.md](roadmap.md).
