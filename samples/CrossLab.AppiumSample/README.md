# CrossLab Appium C# Sample

Connects a standard `Appium.WebDriver` (`9.1.0`) `AndroidDriver` to a CrossLab-managed Android emulator through CrossLab's authenticated `/wd/hub` gateway.

## Prerequisites

- A running CrossLab control plane and Android-capable node agent with Appium + UiAutomator2 enabled.
- .NET 10 SDK.
- (Optional) Build the deterministic demo APK:

```powershell
.\samples\android-demo-app\build.ps1
```

## Run

```powershell
$env:CROSSLAB_URL = "http://127.0.0.1:5080"
$env:CROSSLAB_API_KEY = "<a key with sessions:view, sessions:create and sessions:control>"
$env:CROSSLAB_AVD = "crosslab_tv_val"
$env:CROSSLAB_APK = ".\samples\android-demo-app\dist\crosslab-demo.apk"
dotnet run --project samples/CrossLab.AppiumSample
```

Omit `CROSSLAB_APK` to run a read-only smoke test against the emulator without installing any application.

## What It Demonstrates

1. Creates an Android session via `POST /api/v1/sessions`.
2. Waits until the emulator boots and CrossLab's managed UiAutomator2 session is `Ready`.
3. Optionally uploads and installs an APK via `POST /api/v1/sessions/{id}/android/apps` and launches it.
4. Connects `AndroidDriver` to the authenticated `webDriverUrl` (no duplicate Appium session is created).
5. Reads window size, current package, and current activity.
6. Finds UI elements by accessibility ID, clicks the button, and verifies the label updates.
7. Captures a screenshot and Logcat artifact.
8. Calls `driver.Quit()`, triggering CrossLab's ordered cleanup.
