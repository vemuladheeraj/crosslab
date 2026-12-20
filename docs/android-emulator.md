# Android Emulator Provisioning & Startup (Phase 4, Milestone 4.2.2)

The node agent can validate launch options, start an existing or CrossLab-managed AVD process, track process ownership separately from AVD ownership, capture bounded stdout/stderr diagnostics, detect unexpected exits, and safely stop processes it launched.

All code lives inside `CrossLab.NodeAgent/Android/` behind `IEmulatorProcessService`. There are **no** API, database, dashboard, or browser-runtime changes. **Nothing calls this service yet** — boot readiness and Appium belong to later Phase 4 milestones.

## Process Ownership vs. AVD Ownership

| Scenario | Stop allowed? |
|---|---|
| CrossLab-created AVD, launched by CrossLab | **Yes** |
| User-created AVD, launched by CrossLab | **Yes** (never deletes AVD files) |
| User-created AVD, already running externally | **No** (`ExternalProcessNotOwned`) |
| Unknown emulator process | **No** (`NotFound`) |
| Instance ID / PID / start time mismatch | **No** (`OwnershipMismatch`) |

Launched process metadata (`InstanceId`, `AvdName`, `AvdOwnership`, `ProcessOwnership`, `ProcessId`, `ProcessStartTimeUtc`, `ConsolePort`, `LaunchedAt`) is persisted to `android-emulator-processes.json` alongside `node-state.json`. CrossLab **never** relies on PID alone (guarding against PID reuse) and after an agent restart marks persisted records as `External` rather than blindly terminating any process.

## Resource Configuration & Validation

All options are validated **before** launching the emulator; invalid or unsupported values are refused explicitly:

| Setting | Rules / Flag |
|---|---|
| `AvdName` | Must exist in `IAvdProfileService.GetInventory()` and be `Ready` |
| `DisplayMode` | `Headless` (`-no-window -no-audio`) or `Visible` |
| `ConsolePort` | Optional **even** port `5554..5682` (loopback-only) |
| `CpuCores` | `1..min(16, host CPUs)` → `-cores <n>` |
| `MemoryMb` | `512..min(16384, host RAM)` → `-memory <mb>` |
| `ScreenWidth` / `ScreenHeight` | Specified together, `320..4096` → `-skin <W>x<H>` |
| `ScreenDensity` | `120..640` → `-dpi-device <dpi>` |
| `GraphicsMode` | `Auto`, `Host`, `SwiftShaderIndirect`, `AngleIndirect`, `Guest`, `Off` → `-gpu <mode>` |
| `SnapshotMode` | `Default`, `NoSnapshot` (`-no-snapshot`), `LoadOnly` (`-no-snapshot-save`), `SaveOnly` (`-no-snapshot-load`) |
| `Network` | Validated `-netdelay`, `-netspeed`, `http(s)://` `-http-proxy`, IP-only `-dns-server` |
| `AdditionalArgs` | Strict allow-list only (`-no-boot-anim`, `-no-metrics`, `-no-jni`, `-read-only`, `-verbose`, `-show-kernel`, `-no-skin`) |

No shell is ever invoked (`ProcessStartInfo.ArgumentList`), `stdin` is closed immediately, and flags that could expose ports or override managed settings (`-grpc`, `-ports`, `-qemu`, `-shell`, `-wipe-data`, `-writable-system`, etc.) are rejected.

## Configuration (`Agent:Android`)

| Setting | Default | Range | Meaning |
|---|---|---|---|
| `EmulatorStartupTimeoutSeconds` | `60` | `5–600` | Max time allowed for launch + startup stability window |
| `EmulatorStartupStabilityMs` | `1500` | `0–10000` | Brief post-launch liveness check (not OS boot readiness) |
| `EmulatorStopGraceSeconds` | `10` | `1–60` | Wait period when terminating a tracked process |
| `EmulatorLogMaxLines` | `200` | `20–2000` | Max stdout/stderr lines retained per instance |

## Windows and Linux Differences

- Uses `emulator.exe` on Windows and `emulator` on Linux (resolved via `AndroidSdkLocator`).
- Compares AVD names case-insensitively on Windows and case-sensitively on Linux.
- Passes `ANDROID_SDK_ROOT` and `ANDROID_AVD_HOME` explicitly via `ProcessStartInfo.Environment`.
- Requires no administrator/root privileges.

## Limitations (Milestone 4.2.2)

- Does **not** wait for Android OS boot completion (`sys.boot_completed` / ADB readiness).
- Does **not** integrate Appium, APK install, logcat, or screen recording.
- Does **not** expose control-plane endpoints or dashboard controls yet.
- Does **not** detect externally running emulator PIDs via OS process scanning (by design, to avoid ever touching unrelated user processes).
- Unit-tested with mocked process launchers; not yet run against a live Android emulator.
