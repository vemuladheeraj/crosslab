# Changelog

All notable changes. The format follows [Keep a Changelog](https://keepachangelog.com), and versions follow the [rules here](docs/releasing.md).

## Unreleased

## [0.2.0] - not released

The first version for a public beta.

### Added

- `crosslab setup` installs CrossLab with four profiles, `crosslab doctor` finds problems, and `backup`, `restore` and `upgrade` look after it
- `crosslab exec` runs tests of any language with a session, and collects results and evidence
- Self-contained programs for Windows, Linux and macOS, with installers that verify checksums
- SDKs for .NET, TypeScript and Python
- A complete OpenAPI document, and an API reference on the dashboard
- A GitHub action, and examples for GitLab CI, Azure Pipelines and Jenkins
- Templates for sessions, and settings for screen size, language and time zone
- Import of JUnit, NUnit, TRX and Playwright results, with filters and a comparison of two runs
- Extensions with JSON manifests and signed webhooks
- A page that leads new installations to their first session, a diagnostics page, and a support bundle
- MCP tools for templates, results, diagnostics and reservations
- Organizations, projects, roles, API keys, quotas, reservations and an audit log
- Nodes on several computers, with encrypted traffic
- A live view of Android emulators with touch and keyboard, network recording, and slow networks

### Changed

- Exit codes of `crosslab`: wrong usage is 2 (was 1), an unreachable server 6 (was 1), and a reached limit 7 (was 1)
- With `--json`, `crosslab` writes errors as JSON to standard error

### Upgrade notes

- The database gets new tables at the first start. Existing data stays. Make a backup first: [how to upgrade](docs/upgrading.md).
- Agents of version 0.1 keep working for browser sessions without settings. Upgrade them to use the new ones.

### Known limits

- Images are for x64 only. The programs for macOS and Linux arm64 were built but never started.
- Programs are not code-signed.
- [What is tested and what is not](docs/status.md)
