# Android Apps, Automation, Evidence & Security (Phase 4 Completion)

This guide covers the complete Android automation workflow in CrossLab: APK upload and application management, standard Appium client automation (`Appium.WebDriver` C#), bounded Logcat capture, screenshots, controlled screen recording, interactive streaming deferral, and security controls.

Related documentation:
- [Android Host Capability Discovery](android-discovery.md)
- [AVD Profile Management](android-avd.md)
- [Emulator Process Management, Readiness & Sessions](android-emulator.md)
- [Appium Server & UiAutomator2 Sessions](android-appium.md)
- [Android Runtime Validation Report](android-runtime-validation.md)

---

## 1. End-to-End Android Automation Architecture

```text
External QA Client (Appium.WebDriver / curl / Dashboard)
    │
    │  1. REST API (/api/v1/sessions/{id}/android/*, /screenshots)
    │  2. W3C WebDriver (/wd/hub/* with HTTP Basic sessionId:accessToken)
    ▼
CrossLab Control Plane (ASP.NET Core API + YARP Gateway + PostgreSQL 17)
    │
    │  X-CrossLab-Session-Key (per-session secret, never returned to clients)
    ▼
CrossLab Node Agent (Windows WHPX / Linux KVM)
    ├── AndroidSessionSupervisor (lifecycle, reservations, 8-step ordered cleanup)
    ├── AppiumServerService (single loopback server per node, 127.0.0.1:4723)
    ├── AppiumSessionService + UiAutomator2SystemPortAllocator (private ports)
    ├── AndroidAppService (validated APK temp dir + adb -s <serial>)
    └── AndroidEvidenceService (Appium/ADB screenshots, redacted Logcat, screenrecord)
```

CrossLab remains the sole owner of emulator processes, AVD reservations, and cleanup. Appium never owns emulator processes, and ADB is never exposed outside the Node Agent.

---

## 2. APK Upload & Application Management

All application operations are scoped to the exact managed `adbSerial` of the live CrossLab Android session. Client-supplied host filesystem paths are never accepted.

| Endpoint | Method | Purpose |
|---|---|---|
| `/api/v1/sessions/{id}/android/apps` | `POST` | Upload APK (`multipart/form-data` field `file` or raw binary body) and install/replace via `adb -s <serial> install -r` |
| `/api/v1/sessions/{id}/android/apps/launch` | `POST` | Launch package (optional `activity`); resolves launcher activity via `cmd package resolve-activity --brief` or `monkey` fallback |
| `/api/v1/sessions/{id}/android/apps/terminate` | `POST` | Force-stop package (`am force-stop <pkg>`) |
| `/api/v1/sessions/{id}/android/apps/{packageName}` | `GET` | Inspect whether installed (`pm path`), `versionName`, and `versionCode` (`dumpsys package`) |
| `/api/v1/sessions/{id}/android/apps/{packageName}` | `DELETE` | Uninstall package (`adb -s <serial> uninstall <pkg>`) |

### Safety & Validation
- Upload size limit: `Agent:Android:MaxApkSizeBytes` and `Artifacts:MaxApkSizeBytes` (default `200 MiB`).
- Extension check: `.apk` only when a filename is supplied.
- Structure check (`ApkValidator`): non-empty, ZIP magic (`PK\x03\x04`), contains `AndroidManifest.xml` (inspected in-memory without extracting — zip-slip safe), SHA-256 calculated.
- Server-side temp storage: `<StateDirectory>/tmp-apks/<sessionId:N>/<guid:N>.apk`. Deleted unconditionally in `finally` after install and cleaned during session teardown.
- Package & activity validation (`AndroidAppNameValidator`): strict allow-list regexes; shell metacharacters, flags (`-r`), and path traversal (`..`, `/`, `\`) are rejected with `400 Bad Request` before reaching ADB.
- No shell invocation: every command passes arguments directly via `ProcessStartInfo.ArgumentList`.

### Package Identification
After validating the APK, `AndroidAppService` checks `aapt2 dump badging` (when Android `build-tools` is present) to identify `packageName`, `versionName`, and `versionCode`. If `aapt2` is absent, it falls back to diffing `pm list packages -3` before and after installation and reading versions via `dumpsys package`.

---

## 3. Standard Appium Client Workflow (C#)

CrossLab pre-creates a managed UiAutomator2 session bound to the emulator's ADB serial and private `systemPort`. When a standard Appium client sends `POST /wd/hub/session`, `WebDriverGateway` validates the client capabilities (rejecting attempts to override `appium:udid`, `appium:automationName`, `appium:systemPort`, or `appium:deviceName`), transitions the session `Ready → Running`, and returns the existing managed `sessionId` — **no duplicate Appium session is created**.

### Deterministic Demo APK

A tiny self-contained demo app (`com.crosslab.demo`) is provided under `samples/android-demo-app/`:

```powershell
# Builds and debug-signs samples/android-demo-app/dist/crosslab-demo.apk
powershell -NoProfile -ExecutionPolicy Bypass -File .\samples\android-demo-app\build.ps1
```

It renders a `TextView` (`contentDescription="crosslab_status"`, text `"Hello CrossLab"`) and a `Button` (`contentDescription="crosslab_tap_button"`, text `"Tap me"`) that updates the text to `"Tapped N times"` and logs to Logcat tag `CrossLabDemo`.

### C# Sample (`Appium.WebDriver 9.1.0`)

```powershell
$env:CROSSLAB_URL = "http://127.0.0.1:5080"
$env:CROSSLAB_AVD = "crosslab_tv_val"
$env:CROSSLAB_APK = ".\samples\android-demo-app\dist\crosslab-demo.apk"
dotnet run --project samples/CrossLab.AppiumSample
```

Omit `CROSSLAB_APK` to run a read-only smoke test against the emulator without installing an app.

---

## 4. Evidence: Screenshots, Logcat & Screen Recording

All Android artifacts reuse CrossLab's existing `ArtifactService` and `LocalArtifactStore` with SHA-256 checksums and `X-Content-Type-Options: nosniff` on download.

| Evidence | Endpoint | Kind | Implementation |
|---|---|---|---|
| Screenshot | `POST /api/v1/sessions/{id}/screenshots` | `Screenshot` | Tries Appium W3C `GET /session/{id}/screenshot` first; falls back to `adb -s <serial> shell screencap -p /data/local/tmp/...` + `pull`; validates PNG header; deletes remote & local temp files |
| Logcat | `POST /api/v1/sessions/{id}/android/logcat` | `Logcat` (`logcat.txt`) | Runs `adb -s <serial> logcat -d -t <lines> -v threadtime`, redacts host paths via `AndroidLogRedactor`, bounds bytes (`LogcatMaxBytes`, default `2 MiB` keeping newest tail). Also captured best-effort during cleanup |
| Recording status | `GET /api/v1/sessions/{id}/android/recording` | JSON | Reports active `screenrecord` state |
| Start recording | `POST /api/v1/sessions/{id}/android/recording/start` | JSON | Starts `adb -s <serial> shell screenrecord --time-limit <maxSec> --bit-rate 2000000 /data/local/tmp/crosslab_rec_<guid>.mp4` (capped at `180s`) |
| Stop recording | `POST /api/v1/sessions/{id}/android/recording/stop` | `Video` (`android-recording.mp4`) | Sends `pkill -INT -f <uniqueTag>` (only our own process!), waits for exit/flush, pulls MP4, checks `ftyp` header and `RecordingMaxBytes` (`50 MiB` default), unconditionally deletes remote & local temp files |

### Interactive Live Screen Streaming (Deferred)

CrossLab distinguishes between:
1. **Screenshots** (supported — Appium/ADB PNG).
2. **Video recording** (supported — bounded ADB `screenrecord` MP4).
3. **Live screen streaming** (**deferred**).
4. **Interactive remote control** (**deferred**).

Live streaming is intentionally deferred rather than exposing raw emulator gRPC/console or ADB ports. A secure implementation requires a dedicated Node Agent streaming bridge (e.g., Android Emulator gRPC `streamScreenshot` or `scrcpy-server` behind signed short-lived viewer tickets, matching `ViewerTickets` used by browser noVNC). No inert streaming UI is rendered in the dashboard.

---

## 5. Lifecycle & Ordered Cleanup

`AndroidSessionSupervisor.CleanUpAsync` executes idempotently under a per-session gate in this exact order:

1. Stop accepting new Appium/Android commands (`AcceptingCommands = false`).
2. Stop/finalize any active recording and capture final Logcat (best-effort upload while emulator is still reachable).
3. Delete the managed Appium UiAutomator2 session (`DELETE /session/{id}`).
4. Release the private UiAutomator2 `systemPort` reservation.
5. Stop the exact CrossLab-owned emulator instance (never kills unrelated emulators).
6. Release CPU/RAM/AVD host reservations.
7. Clean temporary APK and evidence directories for the session.
8. Mark cleanup complete (`CleanupState.Done`).

---

## 6. Security Review Checklist

| Control | Enforcement |
|---|---|
| Session token auth on `/wd/hub` | HTTP Basic `sessionId:accessToken` verified against hashed token; `401` on invalid/missing |
| No Appium-ID-only auth | Appium session ID alone is rejected without valid CrossLab credentials |
| Cross-session isolation | Requests addressing another session's `AppiumSessionId` or `artifactId` return `404` |
| Reserved capability protection | `AppiumCapabilityValidator` rejects client overrides for `appium:udid`, `appium:automationName`, `appium:systemPort`, `appium:deviceName` |
| Internal ADB & Appium | Bound to loopback / Node Agent only; never exposed publicly |
| Host-level command blocking | `AppiumCommandGuard` refuses installs from host paths or URLs and recording uploads to other locations, and strips stack traces and host paths from Appium errors |
| Admin endpoint blocking | `/sessions`, `/manage`, `/plugin`, `/driver`, `/shutdown`, `/reset`, and `..` traversal return `404`/`400` |
| APK upload safety | No host paths, `.apk` check, size cap, ZIP/manifest check without extraction, SHA-256, GUID temp filename, cleanup |
| No arbitrary shell execution | `AndroidAppNameValidator` + `ProcessStartInfo.ArgumentList` everywhere |
| Redacted logs | `AndroidLogRedactor` + `AndroidPathRedactor` strip host paths/usernames |
| Private `systemPort` | Stored internally in PostgreSQL; omitted from `SessionDto` and WebDriver responses |
| Safe artifact downloads | `X-Content-Type-Options: nosniff` + `Content-Disposition: attachment` |

---

## 7. Windows & Linux Setup Summary

### Windows (Validated Live)
- Android SDK (`ANDROID_SDK_ROOT`), `platform-tools` (ADB), `emulator`, `build-tools`, WHPX acceleration, JDK 21 (`JAVA_HOME`).
- Node.js, npm, Appium (`npm install -g appium`), UiAutomator2 (`appium driver install uiautomator2`).
- Configure `Agent:Android:Enabled = true` and `Agent:Android:Appium:Enabled = true`.

### Linux (Validated Live on WSL2 Ubuntu 24.04)
- KVM (`/dev/kvm` read/write), OpenJDK 21, Android SDK (`platform-tools`, `emulator`, system image), XCB/XKB shared libraries.
- `libatomic1`, which Node.js 26 needs and minimal Ubuntu images lack.
- Install Node.js LTS, Appium, and UiAutomator2 inside Linux (do **not** invoke Windows `/mnt/c` shims from WSL2).
- Verify with `node --version`, `appium --version`, and `appium driver list --installed --json`.

---

## 8. Live Windows Validation Results (2026-12-20)

Environment: Windows 11, .NET 10, isolated PostgreSQL 17, `D:\Android\Sdk` (`emulator 37.3.10.0`, `adb 37.0.3`, `build-tools 36.0.0`, WHPX), Node.js `v26.8.2`, Appium `4.1.0`, UiAutomator2 `10.8.5`, AVD `crosslab_tv_val` (`android-tv` API 36).

| Check | Result |
|---|---|
| `samples/android-demo-app/build.ps1` | **Pass** (`crosslab-demo.apk`, `12,695` B, SHA-256 `4d65ab6777da58960c7531498d25538ac8463e5ba7cfd442fd5f9cebb3a278b3`) |
| `AppiumServerService` SDK env propagation | **Pass** (worked with zero `ANDROID_SDK_ROOT` / `ANDROID_HOME` env vars exported to the Node Agent) |
| Pass 1 — `samples/CrossLab.AppiumSample` (`Appium.WebDriver 9.1.0`) | **Pass** (`108 s` total; `1920x1080`, `com.crosslab.demo/.MainActivity`, `'Hello CrossLab'` → `'Tapped 1 times'`, screenshot `25,915` B, Logcat `364,341` B, final cleanup Logcat `386,746` B) |
| Pass 2 — API session `Ready` | **Pass** (`106.9 s`, `emulator-5554`, UiAutomator2 session ready) |
| APK upload & install / inspect / launch / terminate / uninstall | **Pass** (`200`, `versionName=1.0.0`, `versionCode=1`) |
| Screenshot (`POST /api/v1/sessions/{id}/screenshots`) | **Pass** (`screenshot-20261220-180709.png`, `26,324` B) |
| Screen recording (`recording/start` → `recording/stop`) | **Pass** (`android-recording.mp4`, `171,948` B, MP4 magic `ftyp`) |
| Final session cleanup | **Pass** (`Completed` / `Done` in `4.1 s`, cleanup Logcat `401,108` B, `ContainerLog` `14,720` B, `0` leftover processes/containers) |

### Live Linux Validation Results (2026-12-20)

Environment: WSL2 Ubuntu 24.04 (KVM), native Linux Node.js `v26.8.2`, npm `11.19.1`, Appium `4.1.0`, UiAutomator2 `10.8.5`, AVD `crosslab_atd_linux` (`aosp_atd` API 36).

| Check | Result |
|---|---|
| Server start, graceful stop, orphan recovery after the agent was killed, external process on `4723` left alone | **Pass** |
| Managed session `Ready`; gateway rejects missing/wrong credentials, foreign session ids, reserved capabilities and host-level commands | **Pass** (`51.5 s`) |
| APK upload & install / inspect / launch / UI taps / terminate / uninstall; invalid and oversized APKs rejected | **Pass** (`'Hello CrossLab'` → `'Tapped 3 times'`) |
| `samples/CrossLab.AppiumSample` | **Pass** |
| Screenshot, Logcat, artifact checksums and path/token scan | **Pass** |
| Screen recording | **Pass only with guest drawing switched on** (`83,757` B MP4); see below |
| Cleanup | **Pass** (`4.6 s`; no emulator, port reservation or temp file left) |

**ATD images do not draw.** `aosp_atd` images ship with `debug.hwui.drawing_enabled=0`. UI automation works, but screenshots are blank and recordings have no frames, so stopping a recording returns `409`. Use a regular system image for visual evidence. For a one-off check, run `adb shell setprop debug.hwui.drawing_enabled 1` and restart the app.

---

## 9. Troubleshooting

| Symptom | Likely Cause & Fix |
|---|---|
| `400 The uploaded file is not a valid APK/ZIP archive` | File is empty, corrupt, or missing `AndroidManifest.xml` |
| `409 The Android session is not ready` | Wait until `state` is `Ready` or `Running`, and ensure node advertises a live `GatewayUrl` |
| `409 The recording has no frames`, or blank screenshots | The AVD uses an Automated Test Device (ATD) image, which does not draw by default (section 8). Some headless/TV images also lack an H.264 encoder |
| `Appium did not create the UiAutomator2 session` | Check `JAVA_HOME`, `ANDROID_SDK_ROOT`, `appium driver list --installed --json`, and `SystemPortRangeStart..End` |
| `driver.Quit()` takes a few seconds | Expected: CrossLab intercepts `DELETE /session/{id}` to stop recording, capture Logcat, delete Appium, and stop the emulator cleanly |
