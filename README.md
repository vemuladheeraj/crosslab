# CrossLab

**Open-source, self-hosted browser and device testing.** CrossLab lets developers and QA engineers run manual and automated tests on desktop browsers, Android browsers and native Android apps, on infrastructure they own.

CrossLab does not reinvent browsers, emulators or WebDriver. It orchestrates proven tools (Selenium Grid, Playwright, Android Emulator, Appium) behind one control plane, one dashboard and one API.

> **Status: Phase 1 (foundation).** The control plane, node registration, health checks and dashboard work. Browser and Android sessions are not implemented yet. See [the roadmap](docs/roadmap.md).

![Dashboard](docs/images/dashboard-phase1.png)

## What works today

- **Control plane API** (ASP.NET Core, .NET 10) with PostgreSQL via EF Core and automatic migrations
- **Node agent** (.NET Worker) that registers a machine, stores its credentials locally and sends heartbeats; runs as a console app, a Windows Service or a Linux container
- **Liveness tracking**: nodes that stop sending heartbeats are marked offline
- **Health endpoints**: `/health/live` and `/health/ready` (database)
- **Dashboard** (React, TypeScript, Tailwind) showing control plane health and execution nodes
- **Docker Compose** stack, CI on Windows and Linux

## Repository layout

```
src/
  ControlPlane/
    CrossLab.Api/             HTTP endpoints, hosting, background jobs
    CrossLab.Application/     Use cases (NodeService), options, abstractions
    CrossLab.Domain/          Entities and rules (ExecutionNode)
    CrossLab.Infrastructure/  EF Core DbContext, migrations, repositories
    CrossLab.Contracts/       DTOs and routes shared with the node agent and clients
  NodeAgent/
    CrossLab.NodeAgent/       Worker service that runs on each execution node
web/dashboard/                React + TypeScript + Tailwind dashboard (Vite)
tests/
  CrossLab.UnitTests/               Domain and application tests
  CrossLab.Api.IntegrationTests/    In-process API tests
deploy/docker/                Dockerfiles and nginx config
docs/                         Architecture, decisions, setup guides
scripts/                      Developer scripts (Windows environment check)
```

See [docs/architecture.md](docs/architecture.md) for how the pieces fit together.

## Quick start (Windows, PowerShell)

Prerequisites: .NET 10 SDK, Node.js 22+, Docker Desktop (or a local PostgreSQL 16+). Run `scripts/verify-environment.ps1` to check your machine; [docs/development/windows-setup.md](docs/development/windows-setup.md) explains each item.

```powershell
# 1. Start PostgreSQL
docker compose up -d postgres

# 2. Run the control plane API (http://localhost:5080). Migrations apply on startup in Development.
dotnet run --project src/ControlPlane/CrossLab.Api

# 3. In a second terminal: register this machine as an execution node
dotnet run --project src/NodeAgent/CrossLab.NodeAgent

# 4. In a third terminal: start the dashboard (http://localhost:5173)
cd web/dashboard
npm install
npm run dev
```

The same commands work on Linux and macOS.

### Run everything in Docker

```powershell
Copy-Item .env.example .env     # then edit the secrets
docker compose up -d --build                  # postgres + api + dashboard
docker compose --profile agent up -d --build  # ...plus a Linux node agent container
```

Dashboard: http://localhost:8080 · API: http://localhost:5080

## Configuration

| Setting | Where | Default (Development) | Notes |
|---|---|---|---|
| `ConnectionStrings:CrossLab` | API | `Host=localhost;...;Password=crosslab` | PostgreSQL connection string |
| `Database:MigrateOnStartup` | API | `true` | Apply EF Core migrations at startup |
| `Nodes:RegistrationToken` | API | `dev-registration-token-change-me` | Shared secret agents present to register. **Change it outside local dev.** |
| `Nodes:HeartbeatIntervalSeconds` | API | `15` | Sent to agents at registration |
| `Nodes:OfflineAfterSeconds` | API | `60` | Missed-heartbeat window before a node is offline |
| `Agent:ControlPlaneUrl` | Agent | `http://localhost:5080/` | |
| `Agent:RegistrationToken` | Agent | dev token | Must match the API |
| `Agent:NodeName` | Agent | machine name | Unique per node |
| `Agent:Capabilities` | Agent | `[]` | Extra tags, e.g. `docker`, `android-emulator` |
| `Agent:StateDirectory` | Agent | `%LOCALAPPDATA%\CrossLab\agent` | Holds the node id and secret |

Any setting can be overridden with environment variables using `__`, e.g. `Nodes__RegistrationToken`, or with `dotnet user-secrets`.

## API (v1)

| Method | Route | Auth | Purpose |
|---|---|---|---|
| GET | `/health/live` | none | Process is up |
| GET | `/health/ready` | none | Database reachable |
| GET | `/api/v1/system/info` | none | Name, version, environment |
| GET | `/api/v1/nodes` | none* | List nodes |
| GET | `/api/v1/nodes/{id}` | none* | One node |
| POST | `/api/v1/nodes/register` | `X-CrossLab-Registration-Token` | Register or re-register a node; returns a node secret once |
| POST | `/api/v1/nodes/{id}/heartbeat` | `Authorization: Bearer <node secret>` | Liveness report |

\* User authentication arrives in a later phase. Until then, keep the API on a trusted network. See [SECURITY.md](SECURITY.md).

The OpenAPI document is served at `/openapi/v1.json` in Development.

## Development

```powershell
dotnet build CrossLab.slnx
dotnet test CrossLab.slnx
cd web/dashboard; npm test; npm run build
```

Adding a database change:

```powershell
dotnet tool restore
dotnet ef migrations add <Name> -p src/ControlPlane/CrossLab.Infrastructure -s src/ControlPlane/CrossLab.Infrastructure -o Persistence/Migrations
```

## Contributing

Contributions are welcome. Read [CONTRIBUTING.md](CONTRIBUTING.md) first, and report vulnerabilities as described in [SECURITY.md](SECURITY.md).

## License

[Apache License 2.0](LICENSE).
