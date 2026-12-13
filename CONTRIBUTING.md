# Contributing to CrossLab

Thanks for helping build CrossLab. This guide covers how to get set up and what we expect in a pull request.

## Getting set up

1. Install the prerequisites listed in the [README](README.md#quick-start-windows-powershell). On Windows, `scripts/verify-environment.ps1` checks them for you.
2. Fork and clone the repository, then follow the quick start to run the API, a node agent and the dashboard.
3. Run the tests before you change anything, so you know the baseline is green:

   ```powershell
   dotnet test CrossLab.slnx
   cd web/dashboard; npm ci; npm test
   ```

## Making a change

- **Open an issue first** for anything larger than a small fix, so we can agree on the approach.
- **Branch** from `main` with a short descriptive name, e.g. `feature/node-drain-endpoint` or `fix/heartbeat-timeout`.
- **Keep the layering**: `Domain` has no dependencies; `Application` depends only on `Domain` and `Contracts`; `Infrastructure` implements `Application` abstractions; `Api` wires everything up. `Contracts` must stay free of server-only types because the node agent references it.
- **Database changes** need an EF Core migration (CI fails otherwise). See the README for the command.
- **Tests**: add or update unit tests for domain and application logic, and integration tests for new endpoints.
- **Warnings are errors** in the .NET build. Fix analyzer warnings rather than suppressing them; if a suppression is justified, explain why in a comment.
- **Dashboard types** in `web/dashboard/src/api/types.ts` mirror `CrossLab.Contracts`; update both together.

## Commit messages

Use the imperative mood and keep the first line under 72 characters, e.g. `Add drain endpoint for execution nodes`. Reference issues with `Fixes #123` where relevant.

## Pull requests

- Fill in the pull request template.
- Keep pull requests focused; split unrelated changes.
- CI must pass on Windows and Linux.
- Never commit secrets, tokens, `.env` files or machine-specific paths.

## Code style

`.editorconfig` defines formatting. Run `dotnet format` before pushing. TypeScript follows the compiler's strict settings in `web/dashboard/tsconfig.json`.

## License

By contributing, you agree that your contributions are licensed under the [Apache License 2.0](LICENSE).
