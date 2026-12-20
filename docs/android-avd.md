# Android AVD Profile Management (Phase 4, Milestone 4.2.1)

The node agent can list the AVDs on its host, read their configuration, check which system images are installed, and create AVDs that CrossLab owns. It does not start emulators, delete AVDs, or install SDK packages.

The code is in `CrossLab.NodeAgent/Android/`, behind `IAvdProfileService`. There are no database, API, dashboard or session changes. **Nothing calls the service yet**: the emulator lifecycle milestone (4.2.2) will.

| Operation | What it does |
|---|---|
| `GetInventory` | Lists all AVDs with owner, state, API level, ABI, system image, device, screen, RAM and CPU |
| `GetSystemImages` | Lists installed system images and marks incomplete installations |
| `DeviceProfiles` | Supported devices: `pixel_6`, `pixel_7`, `pixel_8`, `pixel_tablet`, `tv_1080p` |
| `Validate` | Returns every problem with a request at once |
| `CreateAsync` | Validates, runs `avdmanager`, verifies the result, and records ownership |

## Requirements on the node

- Android SDK with `cmdline-tools` (`latest`, otherwise the highest installed version)
- A Java version the command-line tools accept (17 or newer for current ones), from `JAVA_HOME` or `PATH`
- The requested system image, installed beforehand with `sdkmanager`

## Validation

- The name starts with `crosslab_`, uses only letters, digits, `_` and `-`, and has at most 63 characters.
- The API level is 26 or higher and matches the system image.
- The ABI matches the system image and the host CPU: `x86_64` or `x86` on x64, `arm64-v8a` on Arm64.
- The system image type fits the device: TV images for the TV profile, phone images for the others.
- The system image is installed, with its metadata and `system.img`.

## Ownership

An AVD belongs to CrossLab only if **all** of these are true:

1. Its name starts with `crosslab_`.
2. Its content is in the default folder, `<avd-home>/<name>.avd`, which is not a link.
3. That folder contains `crosslab-owner.json` with the same name.

Everything else belongs to the user, including copies, renamed AVDs, AVDs recreated with `avdmanager --force`, and AVDs with a damaged marker. Later milestones must check `AvdOwnership.CrossLab` before changing or deleting an AVD.

`avdmanager` is never given `--force`, and creation stops if any file with the requested name exists. After a failure, timeout or cancellation, the agent removes only the files of the AVD it was creating. If `avdmanager` reports that the AVD already exists, nothing is removed.

If the agent is killed during a creation, the unfinished AVD has no marker. It then counts as the user's and must be deleted by hand.

## Failures

Failures are returned as `AvdDiagnostic` values with a code (for example `SystemImageNotInstalled`, `JavaNotFound`, `TimedOut`), a message, and optional tool output. SDK, AVD and home folders are replaced by placeholders. Only cancellation throws. `avdmanager` always exits with code 1 on errors, so codes come from its messages; an unknown message becomes `ToolFailed`.

## Windows and Linux

| | Windows | Linux |
|---|---|---|
| Java | `%JAVA_HOME%\bin\java.exe`, then `where java` | `$JAVA_HOME/bin/java`, then `which java` |
| AVD home | `ANDROID_AVD_HOME`, `ANDROID_USER_HOME\avd`, `%USERPROFILE%\.android\avd` | `ANDROID_AVD_HOME`, `ANDROID_USER_HOME/avd`, `$HOME/.android/avd` |
| AVD content paths | Drive paths only; network (`\\server`) and device paths are refused | Absolute paths |

- **No shell.** `avdmanager` is a batch file on Windows and a shell script on Linux; both only start Java. The agent starts Java itself with an argument list.
- **Same AVD home.** The agent passes its AVD home to `avdmanager` as `ANDROID_AVD_HOME`, because Java can resolve the home folder differently.
- **Windows Service.** A service account has its own `%USERPROFILE%`. Set `ANDROID_AVD_HOME`, `JAVA_HOME` and `Agent:Android:SdkRoot` for the service, or it will not see your AVDs and SDK.

## Configuration (`Agent:Android`)

`AvdCreateTimeoutSeconds` (10–600, default 120) limits one `avdmanager` run. The other settings are described in [android-discovery.md](android-discovery.md).

## Limitations

- No API, dashboard or CLI access to these operations yet.
- No deletion, emulator start, hardware customisation (RAM, storage) or system image installation.
- Two agents that share one AVD home both treat each other's managed AVDs as CrossLab's. Give each agent its own `ANDROID_AVD_HOME`.
- Creation was run against a real SDK on Windows only (command-line tools 24.0, Android TV image, API 36). On Linux it is covered by unit tests with a fake `avdmanager`. Phone and tablet profiles have not been created with a real image.
- macOS is not supported.
