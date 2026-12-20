# CrossLab Project Progress

Last updated: **2026-12-20** · Phases 4.1 to 4.2.2 merged into `main`; Milestones 4.2.3 and 4.2.4 on `feature/phase-4-2-3-emulator-readiness`

CrossLab is an open-source, self-hosted browser and device testing platform. It orchestrates proven runtimes (Selenium standalone containers, Playwright remote server, and later Android Emulator/Appium) behind one .NET 10 control plane, node agent fleet, API, and React dashboard.

---

## 1. Fully Completed & Verified

### Phase 1 — Foundation (`main`)
- Modular monolith control plane (`Domain`, `Contracts`, `Application`, `Infrastructure`, `Api`) on **.NET 10** and **PostgreSQL 17**
- Node agent (`CrossLab.NodeAgent`) registration, secret hashing, persistent `node-state.json`, heartbeats, and `NodeLivenessMonitor`
- Health endpoints (`/health/live`, `/health/ready`) and system info (`/api/v1/system/info`)
- React 19 + TypeScript + Vite + Tailwind v4 dashboard shell
- Docker Compose local stack and GitHub Actions CI (`windows-latest`, `ubuntu-latest`, EF migrations, dashboard, Docker builds, E2E)

### Phase 2 — Desktop Browsers & Isolation (`main`, PR #10 & PR #13)
- Session lifecycle state machine (`Requested → Queued → Allocating → Starting → Ready → Running → Stopping → CollectingEvidence → Completed`, plus failure/timeout/cancel states and `CleanupState`)
- Reconciliation by polling (`POST /api/v1/nodes/{id}/sessions/sync` every ~2s, [ADR 0002](adr/0002-node-session-sync.md))
- Two-hop YARP gateway ([ADR 0003](adr/0003-session-gateway.md)) with per-session tokens and short-lived signed viewer tickets
- Hardened per-session containers & networks (Chrome 159, Firefox 161), no privileges, `cap-drop ALL`, CPU/memory/PID limits, no Docker socket or host mounts
- Manual interactive live view (noVNC / RFB over WebSocket)
- Automated Selenium testing through `/wd/hub` ([C# guide](selenium-csharp.md))
- Session isolation and automatic cleanup on stop, failure, expiry, and agent/API restarts
- Evidence collection (screenshots, Chrome console log, container log, metadata, SHA-256 downloads with `nosniff`)
- **Egress filtering** (PR #13): internal isolated Docker networks routed through Squid `egress-proxy`, blocking private, loopback, link-local/metadata, and reserved IPs after DNS resolution, with optional `CROSSLAB_EGRESS_ALLOW`
- `AllowedHosts` protection against DNS rebinding and browser-to-host IP access

---

## 2. Newly Merged Into `main` ([PR #14](https://github.com/vemuladheeraj/crosslab/pull/14))

### Phase 2 Gaps Finished
- **Microsoft Edge** environment (`selenium/standalone-edge:4.55.0-20261212`) and `MicrosoftEdge` / `ms:edgeOptions` probe support
- **Final evidence on timeout**: `SessionCoordinator` now captures metadata, final screenshot, and browser console log when a live session expires on an online node
- **Node draining**: `POST /api/v1/nodes/{id}/drain` and `/undrain`, plus Drain/Resume buttons in the dashboard (`NodeList.tsx`)
- **Artifact retention unit tests**: verified `ArtifactService.ApplyRetentionAsync` removes expired artifacts cleanly

### Phase 3 — Playwright & Evidence
- **Playwright server execution & gateway**:
  - `SessionEngine` (`Selenium` | `Playwright`) and capability-aware scheduling (`browser:*` vs `playwright:*`)
  - `playwright-chromium` and `playwright-firefox` (`mcr.microsoft.com/playwright:v1.66.0-noble`) running `npx playwright run-server --port 3000 --host 0.0.0.0`
  - WebSocket gateway at `/pw/{sessionId}` (control plane + node agent, without forwarding Selenium Basic auth)
  - Reverse proxy rules for `/pw/` in nginx (`deploy/docker/nginx.conf`, `access_log off`) and Vite dev proxy (`vite.config.ts`)
  - Usage guide: [docs/playwright.md](playwright.md)
- **Video recording & binary artifacts**:
  - `ArtifactKind.Video` and `ArtifactKind.PlaywrightTrace` with a separate `MaxVideoSizeBytes` limit (100 MB default)
  - Hardened `ffmpeg` sidecar (`selenium/video:ffmpeg-9.0.3-20261212`), clean stop + `docker cp` extraction, and cleanup
  - Binary upload endpoints: `POST /api/v1/sessions/{id}/artifacts` (client/traces) and `POST /api/v1/nodes/{id}/sessions/{sessionId}/artifacts` (node videos), with Kestrel (`500 MB` ceiling) and nginx (`110m`) limits
- **Local-only on-premise storage**: intentionally kept strictly local via `LocalArtifactStore` (no S3 or external cloud dependency)
- **Test run history & filtering**:
  - `TestRun` entity and EF Core migration `20261220104106_PlaywrightAndTestRuns` (native PostgreSQL `text[]` tags)
  - Endpoints: `GET/POST /api/v1/runs`, `GET /api/v1/runs/{id}`, `POST /api/v1/runs/{id}/complete`
  - Filtering on `GET /api/v1/sessions` (`state`, `browser`, `engine`, `testRunId`, `limit`)
  - Dashboard updates: **Runs** & **RunDetail** pages, **Sessions** filter bar, **NewSession** video/engine/run/test-name/tags fields, **SessionDetail** Playwright WS display
- **CI updates**: deduplicated image pulls (`sort -u`) and pulls `VideoImage`

### Verification Status for PR #14
- **GitHub Actions CI — 6/6 PASSED**:
  - `Backend (ubuntu-latest)`: **pass** (54s)
  - `Backend (windows-latest)`: **pass** (1m36s)
  - `Browser sessions (real containers)`: **pass** (5m31s)
  - `Dashboard`: **pass** (13s)
  - `Docker images`: **pass** (1m6s)
  - `EF migrations up to date`: **pass** (49s)
- **Merged alongside Dependabot updates**: #1 (`actions/setup-node` 7), #4 (`actions/setup-dotnet` 6), #7 (`coverlet.collector` 10.1.1), #8 (`xunit.runner.visualstudio` 4.0.2), #11 (`@types/react` 19.3.4), #12 (`vite` 8.4.4), plus `actions/checkout` 7 (#2) and `actions/upload-artifact` 7 (#3).
- **Local verification**:
  - `dotnet format CrossLab.slnx --verify-no-changes` (Linux .NET 10 SDK container)
  - `CrossLab.UnitTests`: **60 passed, 0 failed** (including `ListAsync` video sidecar filter regression test)
  - `CrossLab.Api.IntegrationTests`: **27 passed, 0 failed**
  - `dotnet ef migrations has-pending-model-changes`: **no pending changes**
  - `docker compose config --quiet`: **exit 0**
  - Dashboard (`typecheck`, `test`, `build`): **18/18 passed**

---

## 3. Still To Verify / Do Next

### Immediate follow-ups
- Add dedicated real-container E2E tests in `tests/CrossLab.E2E.Tests` for:
  - Microsoft Edge sessions
  - Playwright Chromium & Firefox WebSocket connections (`chromium.connect` / `firefox.connect`) inside isolated egress networks
  - `ffmpeg` video sidecar capture + MP4 upload + download
- Test native Windows node agent (`PublishedPort` connectivity & Windows Service) and a remote Linux node

### Next Roadmap Phases
- **Phase 4 — Android**:
  - **Milestone 4.1 — Host capability discovery**: implemented in `CrossLab.NodeAgent/Android/` with passive ADB TCP probe, cautious virtualization detection, privacy-safe capability tags, dashboard node indicators, unit tests, and [docs/android-discovery.md](android-discovery.md)
  - **Milestone 4.2.1 — AVD profile management**: implemented on `feature/phase-4-2-1-avd-management` (based on the 4.1 branch), awaiting review. AVD inventory, system image checks, request validation, creation through `avdmanager` without a shell, and ownership markers; see [docs/android-avd.md](android-avd.md)
    - Verified 2026-12-20: 145 unit and 27 integration tests pass on Windows and in the Linux .NET 10 SDK container; `dotnet format --verify-no-changes`, `docker compose config` and the dashboard (typecheck, 21 tests, build) pass
    - Creation, duplicate rejection and cancellation cleanup also checked against a real SDK on Windows; real-container E2E tests not run
  - **Milestone 4.2.2 — Emulator provisioning & startup**: implemented on `feature/phase-4-2-2-emulator-startup` with strict process ownership (separate from AVD ownership, persisted with `InstanceId`/`PID`/`StartTimeUtc`), validated resource/display/network/`AdditionalArgs` builder, bounded stdout/stderr capture, cancellation/crash handling, and safe stop rules; see [docs/android-emulator.md](android-emulator.md)
  - **Milestone 4.2.3 — Boot readiness & health monitoring**: implemented on `feature/phase-4-2-3-emulator-readiness`, awaiting review. ADB device states, readiness checks (boot property, package manager, activity and window services), a lifecycle state machine separate from the process state, boot timeout, cancellable health monitoring with recovery, and redacted diagnostics; see [docs/android-emulator.md](android-emulator.md)
    - Verified 2026-12-20 on Windows: 198 unit and 27 integration tests pass; dashboard (typecheck, tests, build), `docker compose config` and the EF model check pass; `dotnet format --verify-no-changes` passes in the Linux .NET 10 SDK container
    - ADB and emulator processes are mocked; not run against a real emulator. Real-container browser E2E tests not run
  - **Milestone 4.2.4 — Android sessions & cleanup**: implemented on the same branch, awaiting review. Android sessions in the existing session model, AVD-aware scheduling, node reservations, one cleanup path for every ending, restart recovery that only stops processes proven to be ours, dashboard support, and migration `20261220152639_AndroidSessions` (three nullable columns); see [docs/android-emulator.md](android-emulator.md#android-sessions)
    - Verified 2026-12-20 on Windows: 231 unit, 39 integration and 23 dashboard tests pass. The migration was applied to a populated PostgreSQL 17 database by the API at startup, and rolled back and re-applied with `dotnet ef`
    - ADB and emulator processes are mocked; not run against a real emulator. Real-container browser E2E tests not run
  - **Milestone 4.2.5 — Android runtime E2E validation & hardening**: validated live on **Windows 11 (WHPX)** and **Linux WSL2 Ubuntu 24.04 (KVM)**, plus isolated real-container browser E2E; see [docs/android-runtime-validation.md](android-runtime-validation.md)
    - Verified live on Windows (`android-tv` API 36, ~57–75s) and Linux (`aosp_atd` API 36, ~57–68s quiet host): discovery, AVD inventory, cold boot & ADB readiness, health monitor, duplicate stop, cancellation, artifact redaction, sequential & concurrent same-AVD queueing, crash detection, agent restart recovery, external emulator isolation, and session expiry
    - Verified live against isolated `crosslab-val` Compose stack: `BrowserSessionTests` (6/6), Chrome video MP4 (`session.mp4`, `ftypiso5`), Selenium Edge, Playwright Chromium & Firefox with `PlaywrightTrace` upload
    - Fixed startup/restart capability-wipe race (`AgentWorker` / `AndroidCapabilities.InitialRefreshCompleted`), Playwright unpinned `npx` revision mismatch (`DockerBrowserRuntime.PlaywrightPackage`), cleanup/reservation-release logging, and `DeviceMismatch` failure messaging
    - Added dedicated suites: `tests/CrossLab.E2E.Tests/AndroidSessionTests.cs` (env-gated) and `tests/CrossLab.UnitTests/AndroidEndToEndScenarioTests.cs` (Scenarios A–E)
    - Verified: 253 unit, 39 integration, 23 dashboard tests, EF model check, `docker compose config`, and Linux `dotnet format --verify-no-changes` (`LINUX_FORMAT_OK`)
  - **Milestone 4.3.1 — Appium server & UiAutomator2 driver management**: optional loopback-bound Appium management (`Agent:Android:Appium:Enabled = false` by default), reusing existing process/table/redaction abstractions; see [docs/android-appium.md](android-appium.md)
    - Discovers Node.js, npm, Appium (no shell; resolves Windows shims to JS entrypoint), version, and UiAutomator2 driver with semver compatibility check; never auto-installs or upgrades
    - Single managed loopback server per node with `/status` readiness & health monitoring, ownership-guarded `appium-server-process.json` restart recovery, privacy-safe `android:appium:*` tags, and compact dashboard pills
    - Verified: 277 unit (24 new Appium tests), 39 integration, 24 dashboard tests, EF model check, `docker compose config`; live Windows validation passed (`Node 26.8.2`, `Appium 4.1.0`, `UiAutomator2 10.8.5`, `/status`, restart recovery)
  - **Milestone 4.3.2 — UiAutomator2 session lifecycle & Appium WebDriver gateway**: managed UiAutomator2 sessions through the existing two-hop YARP `/wd/hub` gateway; migration `20261220173316_AppiumSessions` (3 nullable columns: `appium_session_id`, `system_port`, `appium_state`); see [docs/android-appium.md](android-appium.md)
    - Shared `AppiumCapabilityValidator`, unique TCP-verified `UiAutomator2SystemPortAllocator` (`appium-session-ports.json`, never exposed publicly), strict 6-step cleanup order, least-privilege `RuntimeSecret` (sent only to `android:appium:enabled` nodes), and dashboard `SessionDetail` Appium status/URL display
    - Verified: 300 unit, 40 integration (incl. new `AppiumGatewayTests`), 38 dashboard tests, Linux `dotnet format --verify-no-changes` (`LINUX_FORMAT_OK`), EF Core migration applied on PostgreSQL 17, `docker compose config`
    - Live Windows validation passed (`Appium 4.1.0`, `UiAutomator2 10.8.5`, Android TV API 36, `Ready` in `76.1 s`, `GET /wd/hub/session/{id}/window/rect` → `1920x1080`, override `400`, unauth `401`, cross-session/admin `404`, `DELETE` cleanup `4.14 s`, `0` leftover processes/ports)
  - **Milestone 4.3.3 — APK management, real automation, evidence & dashboard (Phase 4 Completion)**: complete; see [docs/android-apps-and-evidence.md](android-apps-and-evidence.md)
    - **APK upload & app lifecycle**: `ApkValidator` (size limit, ZIP `PK\x03\x04`, `AndroidManifest.xml` check without extraction, SHA-256), `AndroidAppNameValidator`, `AndroidAppService` (`aapt2` badging + `pm list` diff fallback, GUID temp APK dir cleaned in `finally`), and REST endpoints under `/api/v1/sessions/{id}/android/apps*` (install/update, launch, terminate, inspect, uninstall)
    - **Evidence**: `ArtifactKind.Logcat`, `AndroidEvidenceService` (Appium W3C screenshot with ADB `screencap` fallback, redacted bounded Logcat, controlled `screenrecord` MP4 with `pkill -INT -f <uniqueTag>` and `ftyp` check), automatic best-effort recording/Logcat upload in `AndroidSessionSupervisor.CleanUpAsync`, and `POST /api/v1/sessions/{id}/screenshots` support for Android
    - **Samples**: deterministic demo APK (`samples/android-demo-app/`, `com.crosslab.demo`) and standalone `samples/CrossLab.AppiumSample` (`Appium.WebDriver 9.1.0`)
    - **Dashboard**: live Android `Take screenshot`, `Capture Logcat`, `Start/Stop recording`, and `Android apps` panel (APK upload/install, package/activity, launch, terminate, inspect, uninstall) in `SessionDetail.tsx`; `Logcat` label in `labels.ts`
    - **Live bug fix**: `AppiumServerService` now forwards `ANDROID_SDK_ROOT` and `ANDROID_HOME` to the Appium child process when `Agent:Android:SdkRoot` is configured
    - **Verified**: `dotnet build` **0 warnings / 0 errors**, `322/322` unit tests, `41/41` API integration tests, `38/38` dashboard tests + typecheck + build, Linux `dotnet format --verify-no-changes` exit 0, EF Core no pending model changes, `docker compose config --quiet` exit 0
    - **Live Windows validation passed**: `CrossLab.AppiumSample` (`Appium.WebDriver 9.1.0`, `1920x1080`, `com.crosslab.demo/.MainActivity`, `'Hello CrossLab'` → `'Tapped 1 times'`, screenshot `25,915` B, Logcat `364,341` B, `driver.Quit()` cleanup) and full API pass (`Ready` in `106.9 s`, APK install/inspect/launch/terminate/uninstall, API screenshot `26,324` B, `screenrecord` MP4 `171,948` B `ftyp`, `Completed`/`Done` in `4.1 s`, `0` leftovers)
    - **Deferred**: live screen streaming & interactive remote control (deferred — see [docs/android-apps-and-evidence.md](android-apps-and-evidence.md#interactive-live-screen-streaming-deferred))
  - **Phase 4 release gate** (2026-12-20): browser regression, live Linux Appium validation and security review
    - **Fixed**: Appium commands that reached the node host (`AppiumCommandGuard`), host paths in Appium errors, APKs over 30 MB (node) and 128 MB (API) refused below the 200 MiB limit, viewer credentials issued for Android sessions, and the missing reason when a recording fails
    - **Verified**: 361 unit and 43 integration tests on Windows and Linux, 38 dashboard tests, 6 browser and 3 Android E2E tests, EF model check, Linux format check, `docker compose config`
- **Phase 5 — Hybrid fleet & Security**: TLS between clients, control plane, and nodes; user authentication & roles; multi-instance API support
- **Later ideas**: macOS nodes, Safari, iOS simulators, Kubernetes deployment

---

## 4. Key Design Decisions & Known Limitations

- **Why Selenium is kept alongside Playwright**: `selenium/standalone-*` bundles Browser + `Xvfb` + VNC/`websockify` + WebDriver (`/wd/hub`), giving CrossLab both interactive manual live view and WebDriver compatibility without reinventing them. Playwright is the modern automation engine right beside it.
- **Why local storage instead of S3**: CrossLab is single-API and self-hosted on-premise today; local disk (`artifacts` Docker volume) keeps deployment simple with zero extra services.
- **Security**: No user accounts or authentication yet — keep CrossLab on `127.0.0.1` / trusted local networks. All hops are plain HTTP today.
- **Node agent privileges**: Mounting `/var/run/docker.sock` gives the node agent control of the Docker host (browser containers never receive it).
- **Windows local builds**: Windows Application Control blocks executing freshly compiled unsigned DLLs directly here, so backend tests and `dotnet ef` are run inside `mcr.microsoft.com/dotnet/sdk:10.0`.
- **Network pool limit**: Default Docker address pools allow roughly ~30 concurrent session networks.
