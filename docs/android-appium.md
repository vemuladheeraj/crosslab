# Android Appium Server & UiAutomator2 Sessions (Phase 4, Milestones 4.3.1 & 4.3.2)

CrossLab node agents can optionally discover Node.js, npm, Appium, and the UiAutomator2 driver, verify driver compatibility, launch one loopback-bound Appium server per node without a shell, monitor its `/status` endpoint, track process ownership, create managed UiAutomator2 sessions for CrossLab-owned emulators, proxy authorized W3C WebDriver commands through the existing two-hop YARP gateway, and clean everything up in strict order.

Appium management is **disabled by default** (`Agent:Android:Appium:Enabled = false`). CrossLab remains responsible for Android emulator and session lifecycle management; Appium never owns emulator processes.

> **Scope**: Milestones 4.3.1 and 4.3.2 cover Appium server management, UiAutomator2 driver verification, system port allocation, UiAutomator2 session lifecycle, capability validation, and the authorized `/wd/hub` gateway. APK installation, `Appium.WebDriver` C# sample usage, Logcat, screenshots, and `screenrecord` MP4 capture are documented in [docs/android-apps-and-evidence.md](android-apps-and-evidence.md). Live screen streaming and interactive remote control remain deferred.

## Architecture & Single-Server Decision

- All code lives inside `CrossLab.NodeAgent/Android/` alongside the existing Android host discovery, AVD, emulator, and readiness services.
- **Reused abstractions**: `IAndroidHostEnvironment`, `IProcessRunner`, `IEmulatorProcessLauncher` / `IEmulatorProcess`, `IHostProcessTable`, `AndroidLogRedactor`, and `AgentOptions.StateDirectory` (no duplicate process management infrastructure).
- **One Appium server per node**: For the current architecture, a single loopback-bound Appium server per node (`127.0.0.1:4723` by default) is sufficient because Appium routes concurrent device sessions by `udid`. Multi-server orchestration is intentionally deferred until needed.

## Prerequisites & Manual Installation

CrossLab **never** installs or upgrades Node.js, Appium, or drivers automatically during Node Agent startup.

| Requirement | Notes |
|---|---|
| Node.js (LTS recommended) | Tested live on Windows with Node.js `v26.8.2` |
| npm | Tested live on Windows with npm `11.19.1` |
| Appium | Tested live on Windows with Appium `4.1.0` |
| UiAutomator2 driver | Tested live on Windows with `appium-uiautomator2-driver` `10.8.5` (`^4.0.0-beta.8`) |
| Android SDK (`ANDROID_SDK_ROOT`) | Required by UiAutomator2 and CrossLab's emulator runtime |
| Java (`JAVA_HOME`) | Required by Android tooling / UiAutomator2 |

Manual installation commands:

```bash
# Install Appium globally
npm install -g appium

# Install the UiAutomator2 driver
appium driver install uiautomator2

# Verify installation and driver version
appium --version
appium driver list --installed --json
```

## Configuration (`Agent:Android:Appium`)

```json
"Agent": {
  "Android": {
    "Enabled": true,
    "Appium": {
      "Enabled": false,
      "AppiumExecutablePath": null,
      "AppiumHost": "127.0.0.1",
      "AppiumPort": 4723,
      "StartupTimeoutSeconds": 60,
      "CommandTimeoutSeconds": 30,
      "HealthCheckIntervalSeconds": 30,
      "LogMaxLines": 200,
      "StopGraceSeconds": 10,
      "SystemPortRangeStart": 8200,
      "SystemPortRangeEnd": 8299,
      "SessionTimeoutSeconds": 300,
      "SessionCommandTimeoutSeconds": 60
    }
  }
}
```

### Validation Rules
- `AppiumHost`: must be a loopback address (`127.0.0.1`, `::1`, or `localhost`). Non-loopback bindings (`0.0.0.0`, `::`, LAN/public IPs) are rejected at startup.
- `AppiumPort`: `1024..65535`.
- `AppiumExecutablePath`: optional; when set, must be an absolute path without control characters. Never falls back silently if missing or invalid.
- `StartupTimeoutSeconds`: `5..300`; `CommandTimeoutSeconds`: `1..120`; `HealthCheckIntervalSeconds`: `5..300`; `LogMaxLines`: `20..2000`; `StopGraceSeconds`: `1..60`.
- Conflict rule: `Agent:Android:Appium:Enabled` cannot be `true` when `Agent:Android:Enabled` is `false`.

## Discovery & Driver Compatibility

`AppiumDiscoveryService` checks in order:
1. **Node.js**: resolves `node` on `PATH` (`where`/`which`) and runs `node --version`.
2. **npm**: checks `npm` presence on `PATH` without running `.cmd`/`.ps1` wrappers through a shell.
3. **Appium**: uses explicit `AppiumExecutablePath` when configured; otherwise checks `PATH` and standard global npm locations. Runs `--version`.
4. **UiAutomator2 driver**: runs `driver list --installed --json`, checks `installed`, reads `version` and `appiumVersion` range, and validates compatibility via `AppiumVersionMatcher` (supporting caret, tilde, comparators, OR-branches, and pre-release ranges like `^4.0.0-beta.8`).

States reported: `Available`, `Unavailable`, `Unsupported` (incompatible driver range or unsupported executable format), or `Unknown` (driver query or JSON parse failure).

When prerequisites are missing or unsupported, Appium remains inactive with a warning log — the Node Agent continues normally and **Android emulator readiness (`android:ready`) is never downgraded**.

## Server Lifecycle & Health Monitoring

`AppiumServerService` transitions through `Stopped → Starting → Ready ↔ Unhealthy → Stopping → Stopped` (with terminal `Failed` / `TimedOut`).

- **Port safety**: Probes `AppiumHost:AppiumPort` before launch; if anything already listens, startup fails with `PortInUse` without touching the external process.
- **Safe launch arguments**:
  `--address <host> --port <port> --base-path / --log-no-colors --log-level info`
  Never passes `--allow-insecure`, `--relaxed-security`, or `--cors`.
- **Readiness**: Polls `GET http://<host>:<port>/status` (no redirects) until JSON `value.ready` is `true`, or until `StartupTimeoutSeconds` expires / process exits / caller cancels.
- **Health monitoring**: Background loop polls `/status` every `HealthCheckIntervalSeconds`, transitioning `Ready ↔ Unhealthy`. Unexpected process exit immediately transitions to `Failed` via the `Exited` event.
- **Idempotency**: Duplicate `StartAsync` while `Starting`/`Ready` returns the active instance; duplicate `StopAsync` while `Stopped` succeeds cleanly.
- **Ownership & restart recovery**: Active metadata (`InstanceId`, `ProcessId`, `ProcessStartTimeUtc`, `Host`, `Port`, `LaunchedAt`) is persisted to `appium-server-process.json` alongside `node-state.json`. On restart, `RecoverOrphanAsync` terminates a recorded process **only** when PID, start time (±2 s), and process name (`node*` or `appium*`) all match.
- **Diagnostics**: Bounded stdout/stderr captured in `EmulatorLogBuffer`; paths redacted via `AndroidLogRedactor`.

## Capability Tags & Dashboard

When `Agent:Android:Appium:Enabled` is `true`, these privacy-safe tags are emitted alongside existing Android tags (zero tags emitted when disabled):

- `android:appium:enabled`
- `android:appium:server:<state>`
- `android:appium:server:running` (only when `Ready`)
- `android:appium:driver:uiautomator2:<state>`

No absolute paths, usernames, or environment variables are ever emitted. `RuntimeCapabilities` and `GatewayUrl()` are untouched.

In the dashboard (`NodesTable.tsx`), compact `appium:` and `uiautomator2:` pills appear only when `android:appium:*` tags are present on a node.

## Security & Isolation

- Bound strictly to loopback (`127.0.0.1`, `::1`, or `localhost`); never exposed externally.
- No shell invocation (`ProcessStartInfo.ArgumentList`, stdin closed immediately).
- No `--allow-insecure`, `--relaxed-security`, or public ADB server exposure.
- External Appium processes are never attached to or terminated.
- Host paths and usernames are stripped from capability tags, dashboard UI, and redacted diagnostics.

## Windows vs. Linux Differences

| Aspect | Windows | Linux |
|---|---|---|
| Discovery lookup | `where` | `which` |
| Launching Appium | Resolves `.cmd`/`.bat`/`.ps1` shims to sibling `node_modules\appium\index.js` (or `build\lib\main.js`) and executes `node.exe` directly — no shell | Executes binary or JS entrypoint directly (via `node` for `.js`/`.mjs`/`.cjs`) |
| Standard fallback paths | `%APPDATA%\npm\node_modules\appium\index.js`, `build\lib\main.js` | `/usr/local/bin/appium`, `/usr/bin/appium` |
| Live validation status (4.3.1) | **Validated live** (`Node 26.8.2`, `npm 11.19.1`, `Appium 4.1.0`, `UiAutomator2 10.8.5`, `/status`, restart recovery) | **Validated live** on WSL2 Ubuntu 24.04 with native Linux Node.js (same versions; `/status`, orphan recovery, `PortInUse`) |

## Troubleshooting

- **Appium not started / `NodeNotFound`**: Install Node.js LTS and verify `node --version` works on `PATH`.
- **`AppiumNotFound`**: Install with `npm install -g appium`, or set `Agent:Android:Appium:AppiumExecutablePath` to the absolute path of `appium` / `index.js`.
- **`DriverMissing`**: Run `appium driver install uiautomator2` as the same user running the Node Agent.
- **`DriverIncompatible`**: Install a UiAutomator2 driver version compatible with your installed Appium major version.
- **`PortInUse`**: Change `Agent:Android:Appium:AppiumPort` or stop the conflicting process manually. CrossLab refuses to touch external processes.
- **`node: error while loading shared libraries: libatomic.so.1`** (Linux): Node.js 26 needs `libatomic1`, which minimal Ubuntu images lack. Install it with `sudo apt install libatomic1`.
- **Windows execution policy**: `appium.ps1` does not matter — CrossLab resolves the JS entrypoint and invokes `node.exe` directly without PowerShell or `cmd.exe`.

## UiAutomator2 Session Lifecycle (Milestone 4.3.2)

When `Agent:Android:Appium:Enabled` is `true`, each Android session follows this lifecycle:

1. Emulator starts and passes all Android readiness checks (`EmulatorReadinessService`).
2. `UiAutomator2SystemPortAllocator` allocates a unique loopback `systemPort` within `[SystemPortRangeStart, SystemPortRangeEnd]`, checking both in-memory reservations and real TCP availability (`ProbeTcpAsync`), and persists it to `appium-session-ports.json`.
3. `AppiumSessionService` creates the UiAutomator2 session (`POST http://<host>:<port>/session`) with CrossLab-controlled W3C capabilities:
   - `platformName`: `"Android"`
   - `appium:automationName`: `"UiAutomator2"`
   - `appium:udid`: `<adbSerial>`
   - `appium:deviceName`: `<avdName>`
   - `appium:systemPort`: `<allocatedPort>` (internal only; **never** exposed in public DTOs)
   - `appium:platformVersion`: mapped from AVD API level when available (e.g. API 36 → `"16"`)
   - `appium:newCommandTimeout`: `SessionTimeoutSeconds` (default `300`)
   - `appium:noReset`: `true`, `appium:fullReset`: `false`
4. Only after Appium returns a safe, valid `sessionId` does the CrossLab session transition to `Ready`.
5. Monitoring watches both the emulator and the Appium server; if either stops unexpectedly, the session fails cleanly.

### Capability Validation (`AppiumCapabilityValidator`)
Shared between the Control Plane gateway and Node Agent:
- Clients **cannot** override reserved capabilities (`appium:udid`, `appium:systemPort`, `appium:automationName`, `appium:deviceName`, `platformName` != `Android`, `appium:avd*`, `appium:app`, `appium:adbPort`, `appium:remoteAdbHost`, `appium:chromedriverExecutable*`, `appium:mjpegServerPort`, `appium:suppressKillServer`, `appium:userProfile`, `appium:allowInsecure`, `appium:denyInsecure`, `appium:relaxedSecurity`).
- Only `appium:platformVersion`, `appium:newCommandTimeout` (`30..3600`), `appium:noReset`, and `appium:fullReset` (mutually exclusive with `noReset`) are accepted from clients; echoing CrossLab's exact managed identity values is permitted during handshake.

### Strict Cleanup Order
Every session ending (user stop, `DELETE /wd/hub/session/{id}`, expiry, crash, failure, shutdown) executes idempotently in this exact order:
1. Stop accepting new commands for the CrossLab session.
2. Delete the Appium UiAutomator2 session (`DELETE /session/{appiumSessionId}`, best-effort).
3. Release the UiAutomator2 `systemPort` reservation (even if Appium is unreachable).
4. Stop the CrossLab-owned emulator instance.
5. Release CPU/RAM/AVD reservations.
6. Mark cleanup complete (`CleanupState = Done`).

On agent restart, `AppiumWorker` recovers any orphaned CrossLab-owned Appium process first and clears stale `appium-session-ports.json` reservations.

## Appium WebDriver Gateway & Authorization

Android sessions with Appium reuse the existing two-hop YARP gateway (`/wd/hub`):
- **Authentication**: HTTP Basic (`<crossLabSessionId>:<accessToken>`). Invalid/missing credentials return `401`.
- **`RuntimeSecret` least privilege**: Sent to Android nodes **only** when the node advertises `android:appium:enabled` or a gateway URL (which the app and evidence endpoints need), and cleared when the session becomes terminal.
- **`GET /wd/hub/status`**: Returns CrossLab-scoped readiness JSON (never proxies raw Appium `/status`).
- **`POST /wd/hub/session`**: Validates client capabilities via `AppiumCapabilityValidator` and returns the already-created managed `AppiumSessionId` without exposing `systemPort` or loopback URLs.
- **`GET/POST/DELETE /wd/hub/session/{appiumSessionId}/...`**: Requires exact match to the authenticated CrossLab session's `AppiumSessionId` (cross-session access returns `404`), blocks path traversal and admin subpaths (`manage`, `plugin`, `driver`, `shutdown`, `reset`, `/sessions`), and routes through the node gateway (`sessions/{id}/appium/{path}`) with `X-CrossLab-Session-Key`.
- **`DELETE /wd/hub/session/{appiumSessionId}`**: Triggers `sessions.StopAsync(id)` so full ordered cleanup runs.
- **Host-level commands are refused** (`AppiumCommandGuard` in the node gateway), because the Appium server has no switch for them:
  - `mobile: installApp`, `mobile: installMultipleApks` and `appium/device/install_app` would install from a path or URL on the node. Upload the APK to CrossLab instead.
  - `remotePath` in `start`/`stop_recording_screen` and `mobile: stopMediaProjectionRecording` would upload from the node to any URL.
  - `GET .../appium/capabilities` would reveal `systemPort`.
- **Appium errors** keep their code and message, without stack traces or host paths.
- Selenium browser `/wd/hub` routing is unchanged.

## Known Limitations

- One managed Appium server per node (no multi-server orchestration).
- Live validation covers Windows 11 and WSL2 Ubuntu 24.04, with `Node 26.8.2`, `Appium 4.1.0` and `UiAutomator2 10.8.5`. Bare-metal Linux was not tested.
- `AppiumCommandGuard` is a block list written for UiAutomator2 `10.8.5`. Review it before moving to another driver version.
- No test-framework runner, screen streaming, or remote input.
- Docker Compose agent has no Android SDK or Appium; run the agent natively on the host.
