# Windows development setup

CrossLab is developed Windows-first. Linux (WSL2) is optional and useful for Linux node-agent work.

Run the checker any time:

```powershell
pwsh -File scripts/verify-environment.ps1   # or: powershell -ExecutionPolicy Bypass -File scripts\verify-environment.ps1
```

## Required for development

| Tool | Install | Why |
|---|---|---|
| .NET 10 SDK | `winget install Microsoft.DotNet.SDK.10` | API, node agent, tests |
| Node.js 22 LTS+ | `winget install OpenJS.NodeJS.LTS` | Dashboard |
| Git | `winget install Git.Git` | Source control |
| Docker Desktop | `winget install Docker.DockerDesktop` | PostgreSQL and the browser containers. Use the WSL2 backend and **Linux containers**. |

PostgreSQL can run in Docker (`docker compose up -d postgres`) or natively (`winget install PostgreSQL.PostgreSQL.17`). If you install it natively, create a `crosslab` user and database matching `appsettings.Development.json`, or override `ConnectionStrings__CrossLab`.

## Smart App Control

Windows 11 may block freshly built, unsigned .NET files (`An Application Control policy has blocked this file`), including `dotnet run` output and `dotnet ef`. You can still run everything through Docker. To run the .NET tooling in a container:

```powershell
docker run --rm -it -v "${PWD}:/src" -w /src mcr.microsoft.com/dotnet/sdk:10.0 bash
```

Building there writes `bin/` and `obj/` into your checkout; delete them before building on Windows again.

## Needed from Phase 4 (Android)

| Tool | Install |
|---|---|
| Android Studio (SDK, platform-tools, emulator) | `winget install Google.AndroidStudio` |
| Java 17+ (Appium tooling) | `winget install Microsoft.OpenJDK.21` |

Set `ANDROID_HOME` to `%LOCALAPPDATA%\Android\Sdk`.

## Virtualization: reading the audit results

The Android Emulator and Docker Desktop both need hardware virtualization. On Windows 11 with Hyper-V or Virtualization-Based Security active, `Get-ComputerInfo` and `Win32_Processor` commonly report:

- `HyperVisorPresent : True`
- `VirtualizationFirmwareEnabled : False`
- `SecondLevelAddressTranslationExtensions : False`

That combination is **expected, not a fault**: once the Windows hypervisor is running it hides those CPU flags from the OS, and the hypervisor could not be running if VT-x were disabled in firmware. To confirm what matters:

1. `docker run --rm hello-world` works → Docker virtualization is fine.
2. `%ANDROID_HOME%\emulator\emulator.exe -accel-check` reports WHPX (Windows Hypervisor Platform) as installed and usable → emulator acceleration is fine. If not, enable **Windows Hypervisor Platform** in *Turn Windows features on or off* and reboot.
3. Only if the hypervisor is *not* present should you look in the BIOS/UEFI for Intel Virtualization Technology (VT-x).

Windows 11 **Home** has no full Hyper-V manager, but it does support WSL2, Virtual Machine Platform and Windows Hypervisor Platform, which is all CrossLab needs.

## WSL2 (optional)

```powershell
wsl --install -d Ubuntu-24.04
```

Use it to build and test the node agent on Linux. Docker Desktop's WSL2 backend shares the engine with WSL, so containers started from either side are visible to both.

## Editors

Any of VS Code (with C# Dev Kit), Visual Studio 2022 17.14+/2026, or Rider. The solution file is `CrossLab.slnx`. VS Code tasks for starting the database, API, agent and dashboard are in `.vscode/tasks.json`.
