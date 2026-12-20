<p align="center">
  <img src="docs/images/logo.png" alt="CrossLab: self-hosted device and browser testing" width="480" />
</p>

# CrossLab

**Open-source, self-hosted browser and device testing.** CrossLab lets developers and QA engineers run manual and automated tests on desktop browsers, Android browsers and native Android apps, on infrastructure they own.

CrossLab does not reinvent browsers, emulators or WebDriver. It orchestrates proven tools (Selenium Grid, Playwright, Android Emulator, Appium) behind one control plane, one dashboard and one API.

> **Status: Phase 3 (Playwright & evidence) implemented.** Isolated Chrome, Firefox and Edge Selenium sessions, Playwright remote server sessions, manual live view, video recording, test run history, local artifact storage, and node draining work for trusted local use. It has no user accounts yet. [What was tested](docs/status.md) · [Roadmap](docs/roadmap.md)

## What works today

- **Browser sessions**: one hardened container and network per session (Chrome, Firefox, Edge via Selenium; Chromium, Firefox via Playwright), removed on stop, failure or expiry; browsers reach public sites only unless you allow a host
- **Manual testing** in the dashboard through a live, interactive view
- **Automated tests**: Selenium via `/wd/hub` ([C# example](docs/selenium-csharp.md)) and Playwright via `/pw/{sessionId}` WebSocket
- **Evidence & history**: screenshots (including on timeout), browser console log, container log, MP4 video recording sidecar, Playwright traces, test runs, session filtering, and local disk artifact storage
- **Nodes**: registration, heartbeats, drain/resume scheduling, capability discovery and capacity-aware allocation
- **Control plane** (ASP.NET Core, .NET 10, PostgreSQL) and **dashboard** (React, TypeScript, Tailwind)

## Repository layout

```
src/
  ControlPlane/
    CrossLab.Api/             HTTP endpoints, hosting, background jobs
    CrossLab.Application/     Use cases (nodes, sessions, scheduling), options, abstractions
    CrossLab.Domain/          Entities and rules (ExecutionNode, BrowserSession)
    CrossLab.Infrastructure/  EF Core DbContext, migrations, repositories
    CrossLab.Contracts/       DTOs and routes shared with the node agent and clients
  NodeAgent/
    CrossLab.NodeAgent/       Runs on each execution node: browser containers and gateway
web/dashboard/                React + TypeScript + Tailwind dashboard (Vite)
tests/
  CrossLab.UnitTests/               Domain and application tests
  CrossLab.Api.IntegrationTests/    In-process API tests
  CrossLab.E2E.Tests/               Real-browser tests (need a running stack)
deploy/docker/                Dockerfiles and nginx config
docs/                         Architecture, decisions, setup guides
scripts/                      Developer scripts (Windows environment check)
```

See [docs/architecture.md](docs/architecture.md) for how the pieces fit together.

## Quick start (Windows, PowerShell)

You need Docker Desktop with Linux containers. Nothing else is required to run CrossLab.

```powershell
Copy-Item .env.example .env   # edit the secrets; set POSTGRES_PORT if 5432 is taken
docker compose up -d --build
```

Open http://localhost:8080, go to **Environments** and start a session. The first session downloads a browser image of a few gigabytes ([pull it beforehand](docs/browser-runtime.md)).

The node agent mounts the Docker socket to create browser containers; read [the Compose guide](docs/docker-compose.md) and [SECURITY.md](SECURITY.md) first.

### Develop

Prerequisites: .NET 10 SDK and Node.js 22+ ([Windows setup](docs/development/windows-setup.md)).

```powershell
docker compose up -d postgres
dotnet run --project src/ControlPlane/CrossLab.Api
dotnet run --project src/NodeAgent/CrossLab.NodeAgent
cd web/dashboard; npm install; npm run dev
```

Run each `dotnet run` in its own terminal. The natively run agent is [not yet tested with browser sessions](docs/status.md).

### Guides

[Getting started](docs/getting-started.md) · [Manual testing](docs/manual-testing.md) · [Playwright](docs/playwright.md) · [Selenium from C#](docs/selenium-csharp.md) · [API](docs/api.md) · [Browser runtime](docs/browser-runtime.md) · [Docker Compose](docs/docker-compose.md) · [Linux node](docs/linux-node.md) · [Troubleshooting](docs/troubleshooting.md)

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
| `Sessions:PublicUrl` | API | `http://localhost:5080/` | Base of WebDriver URLs |
| `Sessions:MaxActiveSessions` | API | `10` | |
| `Sessions:QueueTimeoutSeconds` / `StartupTimeoutSeconds` | API | `120` / `600` | |
| `Sessions:Environments` | API | Chrome, Firefox, Edge, Playwright Chromium/Firefox | Browser catalogue |
| `Artifacts:Directory` / `RetentionDays` / `MaxSizeBytes` / `MaxVideoSizeBytes` | API | `artifacts` / `7` / 10 MB / 100 MB | Local on-disk evidence storage |
| `AllowedHosts` | API | `localhost;127.0.0.1;[::1]` | Other host names are refused |

Browser runtime settings of the agent are in [docs/browser-runtime.md](docs/browser-runtime.md).

Any setting can be overridden with environment variables using `__`, e.g. `Nodes__RegistrationToken`, or with `dotnet user-secrets`.

## API

See [docs/api.md](docs/api.md). The OpenAPI document is served at `/openapi/v1.json` in Development.

## Development

```powershell
dotnet build CrossLab.slnx
dotnet test CrossLab.slnx
cd web/dashboard; npm test; npm run build
docker compose --profile e2e run --rm --build e2e   # real browsers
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
