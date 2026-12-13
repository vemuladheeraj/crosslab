# Notes for AI coding assistants

These instructions apply to every AI tool used on this repo (Claude Code, Codex, Antigravity, Copilot).

## Commands

- Build: `dotnet build CrossLab.slnx` (warnings are errors)
- Test: `dotnet test CrossLab.slnx`
- Real-browser tests: `docker compose --profile e2e run --rm --build e2e`
- Dashboard: `cd web/dashboard && npm run typecheck && npm test && npm run build`
- New migration: `dotnet tool restore && dotnet ef migrations add <Name> -p src/ControlPlane/CrossLab.Infrastructure -s src/ControlPlane/CrossLab.Infrastructure -o Persistence/Migrations`
- Local stack: `docker compose up -d postgres`, then run the API and agent with `dotnet run --project ...`

## Rules

- Respect project dependencies: Domain → nothing; Contracts → nothing; Application → Domain, Contracts; Infrastructure → Application; Api → Infrastructure. The node agent may reference only Contracts.
- Package versions live in `Directory.Packages.props` only. Stay on .NET 10 (LTS) packages (`10.0.x`).
- Every EF model change ships with a migration. Never edit an applied migration.
- Keep `web/dashboard/src/api/types.ts` in sync with `CrossLab.Contracts`.
- Add tests with every behaviour change: unit tests for Domain/Application, integration tests (WebApplicationFactory) for endpoints.
- Use `[LoggerMessage]` source-generated logging and `ConfigureAwait(false)` in library code (analyzers enforce this).
- Never commit secrets, `.env`, `node-state.json` or machine-specific paths. Development tokens in `appsettings.Development.json` are intentionally public placeholders.
- Development is Windows-first: scripts are PowerShell, paths must work on Windows and Linux (`Path.Combine`, no hard-coded separators).
- Scope: see `docs/roadmap.md`. Don't start work from a later phase unless asked.
