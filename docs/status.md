# What is tested

As of 0.2.0. *Live* means with real browsers, emulators or Docker, not with stand-ins.

| Area | Automated tests | Live |
| --- | --- | --- |
| Chrome, Firefox and Edge sessions, live view, evidence, clean-up | Yes, in CI too | Yes |
| Playwright with Chromium, Firefox and WebKit | Yes | Yes |
| Screen size, language and time zone | Yes | Yes |
| Android emulator, Appium, APKs, live screen and input | Yes | Windows (Phase 4) and Linux in WSL 2 with KVM |
| Accounts, roles, tenants, keys, quotas, reservations, audit | Yes | Yes |
| Encrypted traffic to nodes, encrypted evidence | Yes | On one computer |
| `crosslab setup`, `doctor`, `backup`, `restore`, `upgrade` | Yes | Windows with Docker Desktop, profiles `local` and `single-node`, from a checkout and with release images |
| Programs for Linux arm64 and macOS | Built | Never started |
| .NET, TypeScript and Python SDKs | Yes, against the real API code | Yes, with the samples |
| GitHub action, GitLab, Azure and Jenkins examples | Syntax | Their commands ran in Linux containers. None ran on its own service. |
| Release workflow | Its build script ran | Never on GitHub. Nothing is published. |
| MCP server | Yes | Yes |
| Extensions and webhooks | Yes | Yes |

## Not tried

- A node on a separate physical computer
- A certificate from a public authority
- `crosslab setup --profile production` with a public name, and `multi-node` with a second computer
- An upgrade between two published releases, because there is none yet. Upgrading a real older database is tested.
- More than a few Android emulators at once

## Known limits

- One control plane instance. Scheduling and live-view tickets are in its memory.
- Agents that run without the Compose stack do not filter what their browsers can reach ([details](../SECURITY.md)).
- Docker's default address ranges allow about 30 sessions at once on a node.
- Network recording and slow networks need a Chromium browser.
- Webhook events are not kept across restarts.

[The phase reports](README.md) contain the measurements.
