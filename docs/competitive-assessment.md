# Competitive assessment (Phase 5)

Read on 2026-12-20/21 to inform Phase 5. CrossLab copies no code from these projects; each was looked at
only for capabilities and design choices. Licences were checked on each repository.

| | Hearth | Holtdroid | GADS | STF (DeviceFarmer) | CrossLab |
|---|---|---|---|---|---|
| Licence | Apache-2.0 | Apache-2.0 | AGPL-3.0, hub UI proprietary | Apache-2.0 | (this repository) |
| Stack | Rust, Kubernetes | Go | Go, React | Node.js, RethinkDB | .NET 10, PostgreSQL, React |
| Targets | Android emulators | Android emulators | Android and iOS devices | Android devices | Browsers (Selenium, Playwright) and Android emulators |
| Hosting | Kubernetes required | single host | hub plus providers | several services | one Compose stack; Windows and Linux nodes |
| Live screen | WebRTC | scrcpy H.264, WebCodecs | scrcpy / WebDriverAgent | minicap JPEG | H.264 via `screenrecord`, WebCodecs, PNG fallback |
| Input | scrcpy control | scrcpy control | Appium / WDA | minitouch | `adb shell input` per session, allow-listed |
| Instrumentation | — | Frida, HTTPS MITM | — | — | none by default (see diagnostics.md) |
| Multi-tenancy | namespaces | none | users, groups | users, groups | organizations, projects, roles, scoped API keys |
| Automation | ADB | ADB | Appium | ADB | WebDriver, Playwright, Appium, CLI, MCP |

## What Phase 5 took from this

- **WebCodecs H.264 live view** (as in Holtdroid) gives low latency without a media server; CrossLab gets
  frames from `screenrecord` instead of pushing a scrcpy server to the device, so no extra binary runs on
  the emulator. Latency is higher than scrcpy's; input stays at 15 to 40 ms per command.
- **Device reservations and per-device state** (GADS, STF) shaped the Android devices and reservations pages.
- **Instrumentation as opt-in only.** Holtdroid's Frida and MITM are powerful but give code execution and
  traffic access beyond one session. CrossLab documents them as future, opt-in extensions.
- **No mandatory Kubernetes** (unlike Hearth): CrossLab stays a modular monolith that one person can run.

## Where CrossLab is behind

- Physical devices and iOS (GADS, STF).
- scrcpy-grade latency and audio (Holtdroid).
- Request-level Android network inspection (Holtdroid's MITM).
- A device-sharing marketplace across teams (STF groups); CrossLab has shared nodes only.
