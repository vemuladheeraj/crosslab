# Phase 6 report: public beta

21 December 2026, version 0.2.0, branch `feature/phase-5`.

How each result was obtained:

- **Live**: against real browsers, containers, a real emulator or a running installation.
- **Integration**: through the HTTP API or the real command line, in process.
- **Unit**: in isolation.
- **Built**: made successfully, but never started.
- **Not tried** or **blocked**: with the reason.

Everything ran on one Windows 11 computer with Docker Desktop. The Android node ran in WSL 2 (Ubuntu 24.04, KVM). The test
installations had their own Compose projects, ports, volumes and passwords. The existing ones were not touched.

## A. Summary

CrossLab can now be installed with one command, looked after with a command line, and used from .NET, TypeScript, Python, CI systems
and AI agents. Test reports can be imported and compared. Documentation, contribution rules and release automation are in place.

Live use found defects that the automated tests had missed. All of these are fixed, and those marked * have a new automated test:

- `crosslab setup` could not create the first account, because the command line kept a cookie *
- `restore` could not put encrypted evidence back in the HTTPS profile *
- `upgrade` of a checkout failed on a name conflict, and hid the reason *
- `setup --yes` was refused exactly where it is needed: in scripts *
- the Linux program stopped at start on systems without ICU
- report uploads with an XML or JSON content type were refused *
- `sessions wait` kept waiting after a session had failed
- a restore of an older backup left newer tables behind, so that a later upgrade would have failed
- on the overview page, the session table covered the node list on ordinary laptop screens

**Recommendation: public beta ready**, once the owner has published it (section V).

## B. State at the start

Phases 1 to 5.1 were complete: sessions, Android, accounts, tenants, encrypted node traffic and evidence. Missing were an installer, SDKs,
a complete API description, result import, templates, extensions, releases, and most community files. The README described Phase 3.

## C. Installation and first steps

| Part | State |
| --- | --- |
| `crosslab setup` with the profiles `local` and `single-node` | Live, including a second run that changes nothing |
| From an empty folder with release images | Live, with images tagged locally, because none are published |
| `multi-node` and `production` | Integration only. `production` needs a public DNS name |
| Checks for Docker, Compose, memory, disk, ports, name conflicts and existing data | Integration, partly live |
| Random secrets, never printed, never overwritten | Integration and live |
| `doctor`, diagnostics page, support bundle | Live |
| Dashboard's **Getting started** page | Live |
| `install.ps1` and `install.sh`, which verify checksums | Live, including refused tampered files |

## D. Command line

Live on Windows x64 and Linux x64. Linux arm64 and macOS arm64 are built only. New are `setup`, `doctor`, `backup`, `restore`,
`upgrade`, `exec`, `completion`, `config`, templates, reservations, results, comparison and pairing. Old commands still work. Two exit codes changed
([changelog](../CHANGELOG.md)).

## E. to G. SDKs

| | .NET | TypeScript | Python |
| --- | --- | --- | --- |
| Tests | 8 against the real API code | 9, each call checked against the API document | 10, the same way, and strict typing |
| Installed from its package into an empty project, live | Yes | Yes | Yes |
| Used live in a sample | Selenium | Playwright | Selenium and Appium |

They manage sessions, and do not replace Selenium, Playwright or Appium. Changes are never repeated automatically, reads are. Errors and log
output leave out credentials.

## H. API description and versions

The OpenAPI document has 76 paths and 83 schemas. A test compares the committed copy with the running API. The dashboard's API reference sends requests with the
existing sign-in and stores no token. Rules for versions and removals are in [api.md](api.md).

## I. CI systems and samples

| Part | State |
| --- | --- |
| GitHub action | Its scripts ran live in a Linux container. A branch name with shell commands in it had no effect |
| GitLab, Azure Pipelines, Jenkins | Their commands ran live in Linux containers. None ran on its own service |
| Samples for C#, TypeScript, Python, Java and Appium with Python | Live |

## J. MCP

Eight new tools cover templates, results, diagnostics and reservations. All check permissions and are recorded in the audit log. There is still no shell, ADB, file or
network access. Integration tested; a session was driven live with the sample.

## K. Templates

Versioned, and each session keeps the settings and image that it used. This makes a repetition comparable, not identical. Screen, language and
time zone were checked live in Chrome, Edge and Firefox.

## L. Results

JUnit, NUnit, TRX and Playwright reports. Outcomes are taken from the report and never derived. Failure categories are guesses from the message, and are labelled so.
Every format is unit tested; the live samples imported their own reports.

## M. Extensions

Manifests in JSON, without code, read at start. A faulty one is left out and the rest keeps running. Live: a template from an extension, a signed webhook
that its receiver verified, and a manifest for a newer version that was refused.

## N. and O. Repository and documentation

New README, installation guide, tutorials, FAQ, changelog, code of conduct, support page, code owners and issue forms that ask nobody for secrets. The licence stays Apache
2.0. Tests check that links lead somewhere, that documented commands exist, and that no keys are in the text.

## P. Releases and upgrades

`scripts/release.ps1` made 17 files with checksums: the command line for four systems, the agent for three, and the packages. The workflow runs the same script and publishes only
where credentials are set. It has **not run on GitHub**.

An installation with the previous version's schema and data was upgraded live in about 16 seconds, and its data was there afterwards. Restoring a backup was checked live by
decrypting the evidence. An upgrade interrupts the service. There is no upgrade between two published releases to test yet.

## Q. Demonstration

`scripts/demo.ps1` ran from start to end against the HTTPS installation: sign-in, nodes, a browser by hand, Selenium, an AI agent's calls, an Android session, an Appium
test on a real emulator, and results ([guide](demo.md)).

## R. Security and compatibility

- Selenium, Playwright, Appium, sign-in and API keys behave as before. The migration only adds tables and optional columns.
- The new endpoints need a permission; a test covers every endpoint.
- Session settings are a fixed list, checked by the server and again by the node.
- Secrets are left out of support bundles, errors and logs. A search of all files found no key, token or personal path.
- Extensions cannot run code in the server.
- This was an internal review. There was no external one, and images were not scanned.

## S. Test results

| Suite | Result |
| --- | --- |
| Unit, Windows and Linux | 468 of 468 each |
| Integration, Windows with PostgreSQL 17, migrations included | 366 of 366 |
| Integration, Linux, run locally | 353 passed, 1 skipped, because it needs PostgreSQL, and 3 failed, because this report was not written yet |
| Backend check on GitHub, Linux and Windows, with this report | Passed |
| Dashboard: types, tests, build | 64 of 64 |
| TypeScript SDK, Python SDK | 9 of 9, 10 of 10 |
| Real browsers, end to end | 6 of 6 |
| Android on a real emulator, end to end | 3 of 3 |
| Model and migrations agree | Yes |

`dotnet format` reports the order of imports in four files from earlier phases. CI does not check it.

## T. Blocked

- Publishing, and the release workflow on GitHub: needs the owner's approval and credentials
- A public certificate: needs a DNS name
- A node on another computer, macOS and Linux arm64: no such computer here

## U. Limits

One server instance. Images for x64 only. Programs are not signed. Webhook events are lost on a restart. Android on Windows was last tested in Phase 4. The
complete list is on the [status page](status.md).

## V. Readiness

**Public beta ready**, for people who can live with the limits above. Not a claim of production readiness.

Steps that need the owner's approval:

1. Merge the pull request after its checks pass.
2. Decide where to publish, and set the credentials ([releasing.md](releasing.md)).
3. Push the tag `v0.2.0`.
4. Install once from the published files, then announce.

## W. Git

Branch `feature/phase-5`, based on `83f24e8`. Phase 6 was committed as `34bee38` and pushed after the owner approved it. Tags and published packages: none. Two old
issue templates were replaced by forms.

That commit also contains the owner's website, `web/site/`, and its workflow `.github/workflows/pages.yml`. They are not part of Phase 6. A merge to `main`
starts that workflow, which publishes the site if GitHub Pages is turned on for the repository.
