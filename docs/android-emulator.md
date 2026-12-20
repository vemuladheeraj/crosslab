# Android Emulator Startup, Readiness & Sessions (Phase 4, Milestones 4.2.2 to 4.2.4)

The node agent can validate launch options, start an existing or CrossLab-managed AVD process, track process ownership separately from AVD ownership, capture bounded stdout/stderr diagnostics, detect unexpected exits, and safely stop processes it launched. It can then wait until Android has really booted and keep checking that the emulator stays usable. Sessions tie this together: a user asks for an AVD and gets an emulator that is cleaned up afterwards.

All code lives inside `CrossLab.NodeAgent/Android/` behind `IEmulatorProcessService` (the process) and `IEmulatorReadinessService` (Android inside it). `Sessions/AndroidSessionSupervisor` uses both to run [Android sessions](#android-sessions). Appium, streaming and remote control belong to later Phase 4 milestones.

## Process Ownership vs. AVD Ownership

| Scenario | Stop allowed? |
|---|---|
| CrossLab-created AVD, launched by CrossLab | **Yes** |
| User-created AVD, launched by CrossLab | **Yes** (never deletes AVD files) |
| User-created AVD, already running externally | **No** (`ExternalProcessNotOwned`) |
| Unknown emulator process | **No** (`NotFound`) |
| Instance ID / PID / start time mismatch | **No** (`OwnershipMismatch`) |

Launched process metadata (`InstanceId`, `AvdName`, `AvdOwnership`, `ProcessOwnership`, `ProcessId`, `ProcessStartTimeUtc`, `ConsolePort`, `LaunchedAt`) is persisted to `android-emulator-processes.json` alongside `node-state.json`. CrossLab **never** relies on PID alone (guarding against PID reuse) and after an agent restart marks persisted records as `External` until [recovery](#restart-recovery) has checked them.

## Resource Configuration & Validation

All options are validated **before** launching the emulator; invalid or unsupported values are refused explicitly:

| Setting | Rules / Flag |
|---|---|
| `AvdName` | Must exist in `IAvdProfileService.GetInventory()` and be `Ready` |
| `DisplayMode` | `Headless` (`-no-window -no-audio`) or `Visible` |
| `ConsolePort` | Optional **even** port `5554..5682` (loopback-only). Without one, the first free port in `5554..5584` is used. A port that anything already listens on is refused (`PortInUse`) |
| `CpuCores` | `1..min(16, host CPUs)` → `-cores <n>` |
| `MemoryMb` | `512..min(16384, host RAM)` → `-memory <mb>` |
| `ScreenWidth` / `ScreenHeight` | Specified together, `320..4096` → `-skin <W>x<H>` |
| `ScreenDensity` | `120..640` → `-dpi-device <dpi>` |
| `GraphicsMode` | `Auto`, `Host`, `SwiftShaderIndirect`, `AngleIndirect`, `Guest`, `Off` → `-gpu <mode>` |
| `SnapshotMode` | `Default`, `NoSnapshot` (`-no-snapshot`), `LoadOnly` (`-no-snapshot-save`), `SaveOnly` (`-no-snapshot-load`) |
| `Network` | Validated `-netdelay`, `-netspeed`, `http(s)://` `-http-proxy`, IP-only `-dns-server` |
| `AdditionalArgs` | Strict allow-list only (`-no-boot-anim`, `-no-metrics`, `-no-jni`, `-read-only`, `-verbose`, `-show-kernel`, `-no-skin`) |

No shell is ever invoked (`ProcessStartInfo.ArgumentList`), `stdin` is closed immediately, and flags that could expose ports or override managed settings (`-grpc`, `-ports`, `-qemu`, `-shell`, `-wipe-data`, `-writable-system`, etc.) are rejected.

## Process Startup vs. Android Readiness

`IEmulatorProcessService.StartAsync` returns once the emulator **process** has survived its first moments. Android needs much longer. `IEmulatorReadinessService.WaitForReadyAsync(instanceId)` waits for that, and the two are tracked separately: `EmulatorProcessState` describes the process, `EmulatorLifecycleState` describes the whole emulator.

| Lifecycle state | Meaning | Can move to |
|---|---|---|
| `Created` | Known, process not started | `Starting`, any ending |
| `Starting` | Process launched; nobody has waited for Android yet | `WaitingForDevice`, any ending |
| `WaitingForDevice` | ADB does not list the emulator as online | `Booting`, any ending |
| `Booting` | Online in ADB, readiness checks not all passed | `WaitingForDevice`, `Ready`, any ending |
| `Ready` | Every check passed; monitored from now on | `Unhealthy`, `Stopping`, `Stopped`, `Failed` |
| `Unhealthy` | Process runs, but the device is unreachable | `Ready`, `Stopping`, `Stopped`, `Failed` |
| `Stopping` | CrossLab is stopping the process | `Stopped`, `Failed` |
| `Failed`, `TimedOut` | Given up. The process may still run and can be stopped | `Stopping`, `Stopped` |
| `Stopped` | Final | — |

"Any ending" is `Stopping`, `Stopped`, `Failed` or `TimedOut`. Other moves are ignored, so a late check can never revive a stopped emulator.

## Readiness Checks

Checks run every 2 seconds, in this order, and stop at the first that does not pass:

1. `adb devices` lists the emulator's serial as `device`. Not listed, `offline`, `unauthorized`, disconnected and a failed ADB command are told apart.
2. `adb -s <serial> emu avd name` returns the AVD that CrossLab launched.
3. `getprop sys.boot_completed` is `1`.
4. `pm path android` is answered by the package manager.
5. `am get-current-user` and `wm size` are answered by the activity and window services.

Finally the process is checked again before the state becomes `Ready`.

**Whose emulator is it?** ADB derives the serial from the console port (`emulator-5554`). CrossLab always passes an explicit port that nothing was listening on, so an emulator started by someone else has a different serial. If another AVD answers on the serial anyway, the instance fails with `DeviceMismatch`. Every device command names its serial; all of them only read.

## Health Monitoring

A `Ready` emulator gets one background task that waits `HealthCheckIntervalSeconds` between checks and runs a single `adb devices` each time.

| Observation | Result |
|---|---|
| Process exits without being asked to | `Failed` at once, through the exit event |
| Device missing, offline or unauthorized | `Unhealthy` |
| ADB command fails or times out | `Unhealthy` after 3 in a row; a success resets the count |
| Unhealthy device comes back | `Ready` once **all** readiness checks pass again |
| Another AVD answers on the serial | `Failed` |

The task ends when the emulator stops, crashes or fails, and when the agent shuts down. Emulators are monitored independently. Nothing is restarted automatically.

## Failures and Diagnostics

`WaitForReadyAsync` returns failures and throws only when the caller cancels. Neither a timeout nor a cancellation stops the emulator: the caller decides, with `StopAsync`. After a cancellation, waiting can be resumed, with a new timeout.

Each diagnostic has a code, message, lifecycle state, ADB serial, time, whether it is transient, and optional command output. A problem that repeats is recorded once, and at most 50 are kept per emulator. Command output is shortened, and the SDK, AVD and home folders are replaced by placeholders.

Terminal codes are `BootTimedOut`, `ProcessExited`, `ProcessStartFailed`, `DeviceMismatch`, `AdbNotFound`, `SerialUnknown` and `Stopped`. `InstanceNotFound` and `NotOwned` mean the request was refused, for example for an emulator from before an agent restart.

## Android Sessions

Android sessions use the same session model, states, scheduling and node sync as browser sessions. Request one with:

```json
{ "environmentId": "android", "mode": "Automated", "avdName": "crosslab_pixel", "cpu": 2, "memoryMb": 4096 }
```

`avdName` is required, `cpu` must be a whole number, and only `Automated` is supported. A session has an `android` object with `avdName`, `emulatorInstanceId` and `adbSerial`; the last two are filled in once the node has started the emulator. Browser sessions do not have this object. The serial is for information only: ADB is not reachable through CrossLab, and viewer, screenshot and WebDriver endpoints do not work for Android sessions.

### Placement and reservation

A node reports `android:avd:<name>` for up to 32 ready AVDs, next to `android:ready`. The control plane places a session on an online node that has both tags and enough free CPU and memory, counted together with browser sessions. One AVD serves one session per node at a time; further sessions stay `Queued`.

The node checks again before it starts anything: one session per AVD, and no more CPU or memory than the host has across Android sessions. This second check does not know what Docker containers use.

Only AVDs that CrossLab created are offered. `AllowUserAvdSessions` also offers personal ones. Sessions start the emulator with `-read-only`, so nothing a session does is written to the AVD.

### Creation

1. Check that the host is ready and the AVD exists, is `Ready` and may be used.
2. Reserve the AVD, CPU and memory.
3. Start the process and report its instance id and serial (`Starting`).
4. Wait for Android, then report `Ready`.
5. Read the health state every second. A crash fails the session at once. An `Unhealthy` emulator fails it after `UnhealthySessionTimeoutSeconds`; one that recovers in time keeps its session.

Any failure stops the emulator, releases the reservation and reports a reason without host paths.

The control plane also limits startup (`Sessions:StartupTimeoutSeconds`). If that is shorter than the emulator's boot timeout, it ends the session first.

### Cleanup

Stop, expiry, failure, cancellation, a session the control plane no longer knows, a lost control plane and agent shutdown all use the same cleanup. It stops only the instance that session started, then releases the reservation, then reports `Removed`. Repeating it is safe. If the process does not exit, the reservation stays and the next sync tries again. AVD profiles and their data are never deleted.

The last emulator output and diagnostics are stored as the session's container log, with absolute paths removed.

### Restart recovery

Sessions do not survive an agent restart. On startup, and before the first session is accepted, the agent goes through the emulators it recorded:

| What the recorded process id shows | Action |
|---|---|
| No such process | Record removed |
| Start time matches and the name is `emulator*` or `qemu-system*` | Stopped, record removed |
| Anything else | Left alone, record removed |
| Ours, but it does not exit | Record kept, its AVD blocked, retried on the next sync |

The session of a lost emulator fails with a clear reason.

## Configuration (`Agent:Android`)

| Setting | Default | Range | Meaning |
|---|---|---|---|
| `EmulatorStartupTimeoutSeconds` | `60` | `5–600` | Max time allowed for launch + startup stability window |
| `EmulatorStartupStabilityMs` | `1500` | `0–10000` | Brief post-launch liveness check (not OS boot readiness) |
| `EmulatorStopGraceSeconds` | `10` | `1–60` | Wait period when terminating a tracked process |
| `EmulatorLogMaxLines` | `200` | `20–2000` | Max stdout/stderr lines retained per instance |
| `EmulatorBootTimeoutSeconds` | `180` | `30–900` | Time for Android to become ready, counted from the call to `WaitForReadyAsync` and independent of process startup |
| `AdbCommandTimeoutSeconds` | `10` | `1–60` | Limit for each ADB command |
| `HealthCheckIntervalSeconds` | `30` | `5–300` | Pause between health checks of a ready emulator |
| `UnhealthySessionTimeoutSeconds` | `90` | `0–3600` | How long a session survives an unreachable emulator |
| `AllowUserAvdSessions` | `false` | | Lets sessions use AVDs that CrossLab did not create |

The control plane has `Sessions:AndroidCpu` (`2`) and `Sessions:AndroidMemoryMb` (`4096`) as defaults for requests that do not name them.

## Windows and Linux Differences

- Uses `emulator.exe` on Windows and `emulator` on Linux (resolved via `AndroidSdkLocator`).
- Compares AVD names case-insensitively on Windows and case-sensitively on Linux.
- Passes `ANDROID_SDK_ROOT` and `ANDROID_AVD_HOME` explicitly via `ProcessStartInfo.Environment`.
- Uses `adb.exe` or `adb` from the SDK's `platform-tools`, otherwise from `PATH`. The readiness checks are the same on both systems.
- Requires no administrator/root privileges.

## Limitations

- `adb devices` starts the local ADB server if it is not running.
- Cold boots on slow or unaccelerated hosts can take longer than the default 180 seconds; raise `EmulatorBootTimeoutSeconds`.
- The emulator console must accept the agent's user: `emu avd name` needs the same `~/.emulator_console_auth_token` that the emulator uses.
- A crash is noticed immediately, but a lost device only at the next health check.
- The identity check compares AVD names. It cannot tell apart two emulators of the same AVD where one took over the other's port.
- Emulators running from before an agent restart are stopped, not adopted.
- The agent must run directly on the host. The Docker Compose agent has no Android SDK.
- Does **not** integrate Appium, APK install, logcat, or screen recording.
- Does **not** give remote access to the device: no ADB, streaming or input.
- Does **not** detect externally running emulator PIDs via OS process scanning (by design, to avoid ever touching unrelated user processes).
- Unit-tested with mocked processes and ADB responses; not yet run against a live Android emulator.
