# Android Host Capability Discovery (Phase 4, Milestone 4.1)

CrossLab node agents probe the host machine for Android tooling and virtualization readiness without installing software, creating AVDs, starting emulators, or launching the ADB daemon.

All Android discovery code lives strictly inside `CrossLab.NodeAgent/Android/`. The control plane has zero Android SDK dependencies and requires no database or API changes.

## What Is Discovered

| Check | Source | States Reported |
|---|---|---|
| **Android SDK root** | `Agent:Android:SdkRoot`, `ANDROID_SDK_ROOT`, `ANDROID_HOME`, then OS candidate dirs (only if present) | `Available`, `Unavailable` |
| **ADB executable** | `<sdk>/platform-tools/adb(.exe)`, then `where`/`which adb` | `Available`, `Unavailable` |
| **ADB server connectivity** | **Passive TCP connect** to `ADB_SERVER_SOCKET` (`tcp:host:port` or `tcp:port`) or default `127.0.0.1:5037` | `Available`, `Unavailable`, `Unknown` |
| **Emulator executable & version** | `<sdk>/emulator/emulator(.exe)` (or `PATH`), plus `emulator -version` | `Available`, `Unavailable` |
| **Installed platforms** | Enumerates `<sdk>/platforms/*` | `Available`, `Unavailable`, `Unknown` |
| **System images** | Enumerates `<sdk>/system-images/<api>/<tag>/<abi>` | `Available`, `Unavailable`, `Unknown` |
| **Existing AVD profiles** | `emulator -list-avds` (read-only), falling back to `*.ini` under `ANDROID_AVD_HOME`, `ANDROID_USER_HOME/avd` or `~/.android/avd` | `Available`, `Unavailable`, `Unknown` |
| **Host resources** | OS description, architecture, CPU count, total memory, available disk space | Always collected safely |
| **Virtualization / hypervisor** | `emulator -accel-check`, with cautious OS fallback | `Available`, `Unavailable`, `Unsupported`, `Unknown` |

## Windows vs. Linux Behavior

### Windows
- Candidate SDK path checked if env vars are unset: `%LOCALAPPDATA%\Android\Sdk`.
- Executable lookup uses `.exe` suffix and falls back to `where`.
- AVD fallback directory: `%USERPROFILE%\.android\avd`.
- Virtualization: runs `emulator -accel-check` to verify `WHPX`, `AEHD`, or `HAXM` is **installed and usable**. Without `emulator -accel-check` confirming usability, virtualization is reported as **`Unknown`** (never assumed from Windows feature flags alone).

### Linux
- Candidate SDK paths checked if env vars are unset: `$HOME/Android/Sdk` and `/opt/android-sdk`.
- Executable lookup falls back to `which`.
- AVD fallback directory: `$HOME/.android/avd`.
- Virtualization:
  - Runs `emulator -accel-check` first; reports `Available` (`Usable`) only when it confirms acceleration is installed and usable.
  - Fallback if `emulator -accel-check` is unavailable:
    - `/dev/kvm` missing → `Unavailable` (`NotDetected`).
    - `/dev/kvm` exists without read/write access → `Unavailable` (`DetectedNotUsable`).
    - `/dev/kvm` exists and opens read/write → **`Unknown`** (`DetectedUnverified`) — existence and open permission alone do not prove usability.

### Other OS
- Virtualization reports `Unsupported` (`Unsupported`).

## Strictly Passive ADB Probe

Discovery connects directly to the ADB TCP socket (`127.0.0.1:5037`, or `ADB_SERVER_SOCKET`) and immediately closes the connection. It **never** calls `adb devices` or `adb start-server`, so discovery cannot unexpectedly start or alter an existing ADB daemon.

## Capability Tags Reported to the Control Plane

Reported through the existing `NodeDto.capabilities` array (separately from `RuntimeCapabilities`, so `GatewayUrl()` and Selenium/Playwright scheduling are unaffected):

- `android:sdk:<state>`
- `android:adb:<state>`
- `android:adb-server:<state>`
- `android:emulator:<state>`
- `android:platforms:<state>`
- `android:system-images:<state>`
- `android:avds:<state>`
- `android:virtualization:<state>`
- `android:runtime:available` (when SDK, ADB, and emulator are all `Available`)
- `android:ready` (when runtime, system images, and virtualization are all `Available`)

### Privacy
Absolute paths, usernames, environment variables, and raw machine details are **never** emitted in capability tags.

## Configuration (`Agent:Android`)

```json
"Android": {
  "Enabled": true,
  "SdkRoot": null,
  "ProbeTimeoutSeconds": 10,
  "AvdCreateTimeoutSeconds": 120,
  "RefreshIntervalSeconds": 60
}
```

## Current Limitations (Milestone 4.1)

- Discovery itself never creates AVDs; see [android-avd.md](android-avd.md) for AVD management (4.2.1). Emulator lifecycle and Appium sessions are future milestones.
- Detailed counts/names (`platformIds`, `systemImageIds`, `avdNames`, `emulatorVersion`, free disk) are retained in `AndroidCapabilities.CurrentReport` inside the node agent and logged structurally, not yet sent over a dedicated API endpoint.
- No macOS Hypervisor.framework probing yet.
- Windows hypervisor detection does not inspect WMI/DISM without `emulator -accel-check`.
