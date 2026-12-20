# Android Runtime End-to-End Validation (Phase 4, Milestone 4.2.5)

Last validated: **2026-12-20** · Branch: `feature/phase-4-2-3-emulator-readiness`

This document records the real end-to-end validation of CrossLab's Android runtime across Milestones 4.1 through 4.2.4 on **both Windows (WHPX) and Linux (WSL2 Ubuntu 24.04 with KVM)**, together with real-container browser regression validation against an isolated Compose stack.

## 1. Host Environments

### Windows Host (Executed Live)

| Component | Value |
|---|---|
| OS | Microsoft Windows NT 10.0.26300.0 (X64) |
| CPU / RAM | 18 logical CPUs / 23,993 MB RAM |
| .NET SDK | 10.0.405 |
| Java | Eclipse Adoptium JDK 21 (`21.0.13.10002`) |
| Android SDK | `D:\Android\Sdk` (isolated scratch `ANDROID_AVD_HOME`, user `.android\avd` untouched) |
| Android Emulator | `37.3.10.0` (`build_id 16970787`) |
| ADB (`platform-tools`) | Android Debug Bridge `1.0.41`, Version `37.0.3-16887417` |
| Command-line Tools | `cmdline-tools;24.0` (`latest`) |
| Platforms Installed | `android-37.0` |
| System Image | `system-images;android-36;android-tv;x86_64` (rev 4, API 36, Android TV) |
| Virtualization | `WHPX(10.0.26300) is installed and usable.` (exit code 0) |
| Pre-existing Host State | User ADB daemon listening on `127.0.0.1:5037` (PID 20092); untouched throughout |
| Validation Stack | Isolated `postgres:17-alpine` (`127.0.0.1:55433`), `CrossLab.Api` (`127.0.0.1:5180`), native `CrossLab.NodeAgent` (`127.0.0.1:5190`, Docker runtime disabled) |

### Linux Host — WSL2 Ubuntu 24.04 (Executed Live)

| Component | Value |
|---|---|
| OS / Kernel | Ubuntu 24.04.5 LTS (`Linux 6.18.58.1-microsoft-standard-WSL2 x86_64`) |
| CPU / RAM | 18 CPUs / 11,672 MB RAM (3 GB swap), 954 GB free disk |
| .NET Runtime | ASP.NET Core Runtime `10.0.16` (isolated in `/opt/crosslab-android-val/dotnet`) |
| Java | OpenJDK `21.0.13.1` (`openjdk-21-jre-headless`) |
| Android SDK | Isolated `/opt/crosslab-android-val/sdk` (`ANDROID_AVD_HOME=/opt/crosslab-android-val/avd`) |
| Android Emulator | `37.3.10.0` (`build_id 16970787`) |
| ADB (`platform-tools`) | Android Debug Bridge `1.0.41`, Version `37.0.3-16887417` |
| Command-line Tools | `cmdline-tools;24.0` (`latest`) |
| Platforms Installed | `platforms;android-36` |
| System Image | `system-images;android-36;aosp_atd;x86_64` (API 36, Automated Test Device, `pixel_6`) |
| Virtualization | `/dev/kvm` (`crw-rw---- 1 root kvm 10, 232`, read/write); `KVM (version 12) is installed and usable.` (exit code 0) |
| Extra Runtime Package Note | Minimal Ubuntu 24.04 required `libxkbfile1` (and headless XCB/GL deps) for `qemu-system-x86_64` / `qemu-system-x86_64-headless` (`ldd` clean after install) |
| Validation Stack | Native Linux `CrossLab.NodeAgent` (`127.0.0.1:5290`, Docker runtime disabled) connected to isolated `crosslab-val` API (`127.0.0.1:5280`) |

> Note: Linux validation ran in WSL2 Ubuntu 24.04 with real KVM acceleration (not mocked). It has **not** yet been run on a bare-metal/VM native Linux host without WSL2, nor under a non-root user in the `kvm` group.

## 2. Test Suites

Two dedicated Android E2E test suites were added:

1. **`tests/CrossLab.E2E.Tests/AndroidSessionTests.cs`** (live API + NodeAgent suite, gated by `CROSSLAB_ANDROID_E2E_URL` and `CROSSLAB_ANDROID_E2E_AVD`, referencing only `CrossLab.Contracts` so `deploy/docker/e2e.Dockerfile` remains unchanged):
   - Node discovery (`android:ready`, `android:avd:<name>`), full session lifecycle, browser-only endpoint refusal (`409 Conflict`), idempotent duplicate stops, and `Metadata` artifact verification.
   - Invalid request rejection (missing AVD, unknown AVD, `Manual` mode, fractional CPU).
   - Concurrent session requests for the same AVD serialize cleanly (`Queued` until the first finishes).
2. **`tests/CrossLab.UnitTests/AndroidEndToEndScenarioTests.cs`** (full NodeAgent Android stack with faked OS process/file/ADB boundaries, mapped to Scenarios A–E):
   - **Scenario A**: Discovery → AVD inventory → launch → `Ready` → associations → stop → cleanup; `InitialRefreshCompleted` signal.
   - **Scenario B**: Missing SDK, missing emulator binary, invalid AVD, launch exception (redacted), startup timeout, ADB unavailable, device never appears in ADB.
   - **Scenario C**: Device remains `offline`, `sys.boot_completed` never reaches `1`, package manager unavailable, window service unavailable, emulator exits during boot.
   - **Scenario D**: Crash after `Ready`, ADB disconnect after `Ready`, `DeviceMismatch` during monitoring.
   - **Scenario E**: Sequential/repeated start-stop reuse, resource exhaustion refusal, restart recovery with stale `Provisioned` session, unknown external emulator untouched (port skip + PID ownership guard), agent shutdown while multiple sessions are active.

## 3. Windows Live Validation Results

Two isolated AVDs were created in a temporary scratch `ANDROID_AVD_HOME` using `AvdManagerCli` (without touching `C:\Users\vhari\.android\avd`):
- `crosslab_tv_val` (`tv_1080p`, API 36, `android-tv;x86_64`) with `crosslab-owner.json` (`AvdOwnership.CrossLab`).
- `ext_user_tv` (`tv_1080p`, API 36, `android-tv;x86_64`) **without** ownership marker (`AvdOwnership.User`).

| Validation Check | Result | Actual Output / Evidence |
|---|---|---|
| SDK, ADB, emulator, platform, system image, AVD discovery | **Pass** | All 10 `android:*` capability tags + `android:avd:crosslab_tv_val`; `ext_user_tv` hidden (`AllowUserAvdSessions=false`) |
| Passive ADB server probe | **Pass** | `android:adb-server:available` (TCP connect to `127.0.0.1:5037`); pre-existing ADB PID 20092 remained alive |
| Virtualization detection | **Pass** | `WHPX(10.0.26300) is installed and usable.` → `android:virtualization:available` |
| First-registration capability completeness (post-fix) | **Pass** | First registration at **0.83 s** included `android:ready` and `android:avd:crosslab_tv_val` |
| Request validation | **Pass** | Missing AVD, unknown AVD, user AVD, `Manual` mode, fractional CPU all returned HTTP `400` |
| Cold boot & readiness checks (Scenario A) | **Pass** | `emulator-5554` passed `adb devices` (`device`), `emu avd name` (`crosslab_tv_val` / `OK`), `getprop sys.boot_completed` (`1`), `pm path android` (`package:/system/framework/framework-res.apk`), `am get-current-user` (`0`), `wm size` (`Physical size: 1920x1080`) |
| Live health monitor | **Pass** | Remained `Ready` across live periodic health check (`HealthCheckIntervalSeconds=10`) |
| Browser-only endpoints refused | **Pass** | `GET /connection` → HTTP `409`; `POST /screenshots` → HTTP `409` |
| Duplicate stop requests | **Pass** | Two consecutive `POST /stop` requests succeeded; session ended `Completed` / `CleanupState=Done` |
| Artifact redaction | **Pass** | `Metadata` (664 B) and `ContainerLog` (14,793 B / 14,595 B) contained `<path>` placeholders; zero occurrences of username, `D:\Android`, `C:\Users`, or `E:\` |
| Sequential session | **Pass** | 2nd session reached `Ready` on `emulator-5554`, stopped cleanly (`emuProcs=0`) |
| Concurrent same-AVD requests | **Pass** | `s1` reached `Ready` while `s2` stayed `Queued`; stopping `s1` automatically started `s2` to `Ready` |
| Live process tree | **Observed** | `CrossLab.NodeAgent` → `emulator.exe` → `qemu-system-x86_64-headless.exe` |
| Runtime crash (Scenario D) | **Pass** | Killed `emulator.exe` PID tree while `Ready` → `ProcessExited` → `ExecutionFailed`/`Done`, store `[]`, `emuProcs=0`, reservation released |
| Agent restart recovery (Scenario E) | **Pass** | Force-killed `NodeAgent` without `/T` (leaving emulator alive); on restart, first heartbeat retained `android:ready` + `android:avd:crosslab_tv_val`, `RecoverOrphansAsync` terminated the orphan (`emuProcs=0`, store `[]`), stale session ended `ExecutionFailed`/`Done` |
| External emulator isolation (Scenario E) | **Pass** | External `ext_user_tv` started on port `5580` (PID 34432); CrossLab chose `emulator-5554`, stopped cleanly, and left PID 34432 alive |
| Session expiry (Scenario E) | **Pass** | `timeoutMinutes: 1` transitioned to `TimedOut`/`Done`, `emuProcs=0`, store `[]` |
| Cleanup observability log | **Pass** | Emitted `Cleaned up Android session ... (instance=...) and released reservation` |

## 4. Linux Live Validation Results (WSL2 Ubuntu 24.04 + KVM)

Two isolated AVDs were created in `/opt/crosslab-android-val/avd` using `AvdManagerCli`:
- `crosslab_atd_linux` (`pixel_6`, API 36, `aosp_atd;x86_64`) with `crosslab-owner.json` (`AvdOwnership.CrossLab`).
- `ext_linux_atd` (`pixel_6`, API 36, `aosp_atd;x86_64`) **without** ownership marker (`AvdOwnership.User`).

| Validation Check | Result | Actual Output / Evidence |
|---|---|---|
| SDK, ADB, emulator, platform, system image, AVD discovery | **Pass** | All `android:*` tags + `android:avd:crosslab_atd_linux` on first registration (**3.33 s**); `ext_linux_atd` hidden |
| Passive ADB server probe | **Pass** | Reported `android:adb-server:unavailable` without starting the ADB daemon |
| KVM acceleration detection | **Pass** | `KVM (version 12) is installed and usable.` → `android:virtualization:available` |
| Cold boot & readiness checks (Scenario A) | **Pass** | `emulator-5554` passed `adb devices` (`device`), `emu avd name` (`crosslab_atd_linux` / `OK`), `getprop sys.boot_completed` (`1`), `pm path android` (`package:/system/framework/framework-res.apk`), `am get-current-user` (`0`), `wm size` (`Physical size: 1080x2400`) |
| Live health monitor | **Pass** | Remained `Ready` across live periodic health check (`HealthCheckIntervalSeconds=10`) |
| Duplicate stop & cleanup | **Pass** | `Completed` / `CleanupState=Done` in **3.55 s**, `0` remaining processes (`[]`), store `[]` |
| Artifact redaction | **Pass** | `Metadata` (665 B) and `ContainerLog` (8,686 B) had zero `/opt/crosslab-android-val` leaks (`<path>` present in `ContainerLog`) |
| Live Linux process tree | **Observed** | Single process `qemu-system-x86` (truncated `/proc/<pid>/comm` of `qemu-system-x86_64-headless`, child of `dotnet`) |
| Sequential session | **Pass** | 2nd session reached `Ready` on `emulator-5554`, stopped cleanly (**4.06 s**, `0` processes) |
| Cancellation during boot | **Pass** | Stopping a booting session cleanly ended `Cancelled` / `Done`, stopped emulator, released reservation, saved `ContainerLog` (8,246 B) |
| Runtime crash (Scenario D) | **Pass** | `SIGKILL` emulator PID 17321 while `Ready` → `ExecutionFailed`/`Done` (`exit code 137`), `procs=[]`, `store=[]` |
| Agent restart recovery (Scenario E) | **Pass** | `SIGKILL` only agent PID 17270 (orphan PID 17719 survived); restarted agent logged `Recovery of emulator ... (pid=17719): Terminated`, `procs=[]`, `store=[]`, stale session ended `ExecutionFailed`/`Done` |
| External emulator isolation (Scenario E) | **Pass** | External `ext_linux_atd` started on port `5580` (PID 18165); CrossLab chose `emulator-5554`, stopped `Completed`/`Done`, and left PID 18165 alive |
| Cleanup observability log | **Pass** | Emitted `Cleaned up Android session ... (instance=...) and released reservation` |

## 5. Measured Startup & Boot Timings

No performance targets are assumed; all figures are observed measurements.

| Host / Profile | Measurement | Observed Value |
|---|---|---|
| Windows (`WHPX`, `android-tv` API 36, 2 vCPU / 2 GB) | Discovery + first registration (post-fix) | **0.83 s** (1.3 s before fix) |
| Windows | `Requested` → `Starting` / serial assigned | **2.75 s** / **6.88 s** |
| Windows | Cold boot Pass 1 Session 1 | **75.41 s** end-to-end (~71.5 s from launch) |
| Windows | Sequential Pass 1 Session 2 | **56.67 s** end-to-end |
| Windows | Concurrent pair Pass 3 (`s1` / `s2`) | **57.76 s** / **66.65 s** |
| Windows | Stop + cleanup (`Completed` / `Done`) | **3.22 s – 4.14 s** |
| Linux (`KVM`, `aosp_atd` API 36, 2 vCPU / 2 GB) | Discovery + first registration | **3.33 s** |
| Linux | `Requested` → `Starting` / serial assigned | **1.54 s** / **3.58 s** |
| Linux | Cold boot Session 1 (quiet host) | **67.92 s** end-to-end |
| Linux | Sequential Session 2 (concurrent Docker builds/pulls) | **154.04 s** end-to-end |
| Linux | Crash test Session 3 (quiet host) | **56.58 s** end-to-end |
| Linux | Restart test Session 4 | **75.60 s** end-to-end |
| Linux | External-emulator test Session 5 (2 emulators running) | **182.34 s** end-to-end |
| Linux | Stop + cleanup (`Completed` / `Done`) | **3.55 s – 4.06 s** |

## 6. Bugs Found & Hardened

1. **Android Startup/Restart Capability Wipe Race (Fixed)**:
   - *Observed live on Windows*: `AgentWorker` sent its first heartbeat before `AndroidDiscoveryWorker` finished its initial `RefreshAsync`, temporarily replacing `android:ready` and `android:avd:*` tags in PostgreSQL with `["os:windows"]` for ~15s.
   - *Fix*: Added `AndroidCapabilities.InitialRefreshCompleted` and bounded 10s wait in `AgentWorker` before its first registration/heartbeat. Verified live on both Windows and Linux.
2. **Playwright Unpinned `npx` Revision Mismatch (Fixed)**:
   - *Observed live in isolated browser E2E*: `mcr.microsoft.com/playwright:v1.66.0-noble` does not pre-install `playwright` globally (it bundles `chromium-1259` and `firefox-1586`). Unpinned `npx playwright run-server` downloaded `playwright@1.66.1`, failing with `Executable doesn't exist at /ms-playwright/chromium_headless_shell-1260/...`.
   - *Fix*: Added `DockerBrowserRuntime.PlaywrightPackage(string image)` to pin `npx --yes playwright@<version> run-server` from the image tag (`v1.66.0-noble` → `playwright@1.66.0`). Updated `NodeAgentRuntimeTests.cs`. Verified live on both `playwright-chromium` and `playwright-firefox` with `PlaywrightTrace` uploads.
3. **Cleanup & Reservation-Release Logging (Hardened)**:
   - Added structured `[LoggerMessage]` `LogCleanedUp` in `AndroidSessionSupervisor.CleanUpAsync`.
4. **`DeviceMismatch` Failure Message (Hardened)**:
   - Updated `AndroidSessionSupervisor.WatchAsync` to report `"The emulator failed identity verification."` instead of `"The emulator stopped unexpectedly."` on `DeviceMismatch`.

## 7. Formatting Investigation

Windows `dotnet format CrossLab.slnx --verify-no-changes` reported whitespace diffs on 6 files:
- `SessionMapping.cs` (lines 41–42)
- `SessionScheduler.cs` (lines 61–62)
- `AndroidDeviceService.cs` (lines 77–79)
- `AvdManagerCli.cs` (lines 27–28)
- `SystemImageCatalog.cs` (lines 75–76)
- `AndroidSessionSupervisor.cs` (lines 251–254)

Investigation findings:
- **All 6 files are stored with LF (`CRLF=False`)**.
- **5 of the 6 have zero uncommitted changes** (originated in commits `ec82339` and `65c026f`).
- In `AndroidSessionSupervisor.cs`, lines 251–254 are pre-existing from `65c026f`; Phase 4.2.5 edits added zero formatting issues.
- The Windows warnings stem from host-OS `\r\n` normalization around inline `//` comments inside multi-line expressions.
- **`dotnet format CrossLab.slnx --verify-no-changes --no-restore` exits `0` (`LINUX_FORMAT_OK`) inside `mcr.microsoft.com/dotnet/sdk:10.0`** (re-verified after all code changes).
- None of the 6 unrelated formatting blocks were altered.

## 8. Browser Real-Container E2E & Final Regression Results

Ran against an isolated Compose project `crosslab-val` (`127.0.0.1:5280` / `8280` / `55532`, `crosslab-val-egress-proxy`; user's existing Compose stack on `5080`/`8080`/`55432` was left untouched and verified healthy before and after):

| Check | Result | Details |
|---|---|---|
| `CrossLab.E2E.Tests` (`crosslab-val`) | **6 passed, 3 skipped, 0 failed** | Chrome (26 s), Firefox (19 s), isolation (30 s), manual noVNC + duplicate stop (17 s), egress proxy (14 s), expiry (1 m 6 s); 3 `AndroidSessionTests` skipped without Android env vars |
| Chrome video sidecar (`recordVideo: true`) | **Pass** | `session.mp4` uploaded & downloaded (`200 OK`, `video/mp4`, `X-Content-Type-Options: nosniff`, `71,517` B, valid `ftypiso5` header, `0` leftover containers) |
| Selenium Edge (`4.55.0-20261212`) | **Pass** | Ready `8.69 s`, title `'Example Domain'`, screenshot captured (`92,616` b64 chars), `Completed/Done` (`4.16 s`), `0` leftover containers |
| Playwright Chromium (`v1.66.0-noble`) | **Pass** (post-fix) | Unauthenticated `/pw/{id}` rejected `401`; with Bearer auth: Ready `11.22 s`, `'Example Domain'`, `PlaywrightTrace` (`12,168` B, HTTP `200`), `Completed/Done` (`4.62 s`), `0` leftover containers |
| Playwright Firefox (`v1.66.0-noble`) | **Pass** (post-fix) | Ready `8.23 s`, `'Example Domain'`, `PlaywrightTrace` (`42,021` B, HTTP `200`), `Completed/Done` (`5.19 s`), `0` leftover containers |
| `dotnet build CrossLab.slnx` | **Pass** | 0 warnings, 0 errors |
| `CrossLab.UnitTests` | **Pass** | **253 passed, 0 failed, 0 skipped** |
| `CrossLab.Api.IntegrationTests` | **Pass** | **39 passed, 0 failed, 0 skipped** |
| Dashboard (`typecheck`, `test`, `build`) | **Pass** | `tsc -b` clean, **23/23** tests, `vite build` clean |
| `dotnet format --verify-no-changes` (Linux SDK) | **Pass** | Exit `0` (`LINUX_FORMAT_OK`) |
| `dotnet ef migrations has-pending-model-changes` | **Pass** | No pending model changes |
| `docker compose config --quiet` | **Pass** | Exit `0` |

Temporary `crosslab-val` containers, networks, volumes, and local images were removed (`down -v --rmi local`).

## 9. Windows vs. Linux Differences Observed

- **Process tree**: Windows runs `emulator.exe` → `qemu-system-x86_64-headless.exe`; Linux execs directly into `qemu-system-x86_64-headless` (shown as `qemu-system-x86` in `/proc/<pid>/comm`).
- **Teardown lag**: Windows briefly showed 2 emulator processes immediately after `CleanupState=Done` in Pass 1 Session 1 (exited before the next check; all later sessions ended with `0`). Linux consistently reported `0` processes immediately after stop/crash/recovery.
- **Minimal Linux host dependencies**: Ubuntu 24.04 minimal images require `libxkbfile1` (and XCB/GL shared libs) before `emulator -version` or `qemu-system-x86_64-headless` can start.
- **Acceleration**: Windows uses `WHPX`/`AEHD`/`HAXM`; Linux uses `KVM` (version 12 verified in WSL2).

## 10. Remaining Limitations & Readiness for Phase 4.3 (Appium)

- Linux validation ran on WSL2 Ubuntu 24.04 as `root`; testing on a native Linux host with a non-root user in the `kvm` group is recommended before production Linux fleet rollout.
- Phone/tablet Google APIs images (`google_apis` / `google_apis_playstore`) have not yet been booted live (Android TV API 36 was tested on Windows, `aosp_atd` API 36 on Linux).
- `android:avd:*` tags are capped at 32 ready AVDs per node (64-capability control plane ceiling).
- Sessions run `-read-only` (guest state discarded on exit); pre-restart emulators are terminated rather than adopted.
- `BrowserSessionTests.cs` does not yet include permanent automated tests for Edge, Playwright Chromium/Firefox, or video recording (those were executed as live validation scripts in this milestone).
- Isolated Linux Android validation tooling remains under `/opt/crosslab-android-val` inside WSL2 and can be reused or removed (`rm -rf /opt/crosslab-android-val`).
- **Phase 4.3 Readiness**: Both Windows (WHPX) and Linux (WSL2 KVM) Android runtimes, plus all 5 browser environments and evidence flows, are now live-validated and clean. CrossLab is **ready to begin Phase 4.3 Appium integration**.
