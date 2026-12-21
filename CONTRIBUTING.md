# Contributing to CrossLab

Thanks for helping build CrossLab. This guide covers how to get set up and what we expect in a pull request.

Questions are welcome in Discussions; [SUPPORT.md](SUPPORT.md) says where to ask what. Everybody follows the [code of conduct](CODE_OF_CONDUCT.md).

## Getting set up

You need Docker, the .NET 10 SDK and Node.js 22 or newer. For the Python SDK, also Python 3.10 or newer. On Windows,
`scripts/verify-environment.ps1` checks them ([Windows setup](docs/development/windows-setup.md)).

Fork and clone the repository. Then start the parts that you work on, each in its own terminal:

```powershell
Copy-Item .env.example .env   # then replace the example secrets
docker compose up -d postgres
```

```powershell
dotnet run --project src/ControlPlane/CrossLab.Api
```

```powershell
dotnet run --project src/NodeAgent/CrossLab.NodeAgent
```

```powershell
cd web/dashboard; npm ci; npm run dev
```

The API listens on http://localhost:5080 and the dashboard on http://localhost:5173. The API's log shows how to create the first account. To run
everything in containers instead, use `docker compose up -d --build`.

## Where things are

| Folder | Content |
| --- | --- |
| `src/ControlPlane` | The server: `Domain`, `Application`, `Infrastructure`, `Contracts` and `Api` |
| `src/NodeAgent` | The agent that runs browsers and emulators on each node |
| `src/Cli` | The `crosslab` command |
| `sdk` | The .NET, TypeScript and Python SDKs, and the generator for their types |
| `web/dashboard` | The dashboard: React, TypeScript, Tailwind |
| `integrations` | The GitHub action |
| `samples` | Small projects that users copy |
| `tests` | Unit, integration and real-browser tests |
| `deploy`, `scripts` | Images, Compose files, release and backup scripts |
| `docs` | Documentation. [architecture.md](docs/architecture.md) explains how the parts work together. |

## Tests

| Command | Covers |
| --- | --- |
| `dotnet test CrossLab.slnx` | Domain, application, API, command line, setup and documentation |
| `npm run typecheck; npm test; npm run build` in `web/dashboard` | Dashboard |
| `npm test` in `sdk/typescript` | TypeScript SDK |
| `python -m pytest` in `sdk/python`, after `pip install -e ".[dev]"` | Python SDK |
| `docker compose --profile e2e run --rm --build e2e` | Real browsers, against a running stack |

Run them before you change anything, so that you know what worked before.

The integration tests use an in-memory database. Set `CROSSLAB_TEST_POSTGRES` to the connection string of an **empty, disposable** PostgreSQL server to also
test migrations.

## Changing the database

```powershell
dotnet tool restore
```

```powershell
dotnet ef migrations add <Name> -p src/ControlPlane/CrossLab.Infrastructure -s src/ControlPlane/CrossLab.Infrastructure -o Persistence/Migrations
```

Migrations only go forward. Never change one that was merged, and never delete data without a way to keep it.

## Changing the API

Endpoints declare who may call them, and answers have typed results. After a change, update the committed description and the SDK types:

```powershell
$env:CROSSLAB_UPDATE_OPENAPI = "1"; dotnet test tests/CrossLab.Api.IntegrationTests --filter OpenApi; $env:CROSSLAB_UPDATE_OPENAPI = $null
```

```powershell
node sdk/generate.mjs
```

Follow the [rules for changes](docs/api.md#versions-and-changes): add, and do not rename or remove.

## Working on the node agent

It may reference only `CrossLab.Contracts`. Browser containers need Docker with Linux containers. For Android, see [emulators](docs/android-emulator.md) and
[Appium](docs/android-appium.md). Test on Windows and on Linux if you touch processes, paths or networking.

## Making a change

- **Open an issue first** for anything larger than a small fix, so we can agree on the approach.
- **Branch** from `main` with a short descriptive name, e.g. `feature/node-drain-endpoint` or `fix/heartbeat-timeout`.
- **Keep the layering**: `Domain` has no dependencies; `Application` depends only on `Domain` and `Contracts`; `Infrastructure` implements `Application` abstractions; `Api` wires everything up. `Contracts` must stay free of server-only types because the node agent references it.
- **Database changes** need an EF Core migration (CI fails otherwise). See [above](#changing-the-database).
- **Tests**: add or update unit tests for domain and application logic, and integration tests for new endpoints.
- **Warnings are errors** in the .NET build. Fix analyzer warnings rather than suppressing them; if a suppression is justified, explain why in a comment.
- **Dashboard types** in `web/dashboard/src/api/types.ts` mirror `CrossLab.Contracts`; update both together.

## Commit messages

Use the imperative mood and keep the first line under 72 characters, e.g. `Add drain endpoint for execution nodes`. Reference issues with `Fixes #123` where relevant.

## Pull requests

- Fill in the pull request template.
- Add a line under *Unreleased* in [CHANGELOG.md](CHANGELOG.md) if users notice the change.
- Keep pull requests focused; split unrelated changes.
- CI must pass on Windows and Linux.
- Never commit secrets, tokens, `.env` files or machine-specific paths.

## Code style

`.editorconfig` defines formatting. Run `dotnet format` before pushing. TypeScript follows the compiler's strict settings in `web/dashboard/tsconfig.json`.

## License

By contributing, you agree that your contributions are licensed under the [Apache License 2.0](LICENSE).
