# Appium with Python

Starts an emulator, installs an app if you give one, and reads the screen with Appium. It uses the `crosslab-client` package.

## You need

1. A CrossLab server with a [node that has Android and Appium](../../docs/getting-started.md#start-an-android-emulator).
2. A key with `sessions:view`, `sessions:create` and `sessions:control`.
3. Python 3.10 or newer.

## Run

```powershell
$env:CROSSLAB_URL = "http://localhost:8080"
$env:CROSSLAB_API_KEY = "<your key>"
$env:CROSSLAB_AVD = "<a name from: crosslab devices>"
$env:CROSSLAB_APK = "samples/android-demo-app/dist/crosslab-demo.apk"   # optional, build it first
```

```powershell
python -m pip install -r samples/appium-python/requirements.txt
```

```powershell
python samples/appium-python/smoke.py
```

## What you should see

The screen's size, the package in front, and `Done`. A cold boot takes one to several minutes. The session keeps a screenshot and the device log.

If the session fails to start, its page and `crosslab doctor` say what the node lacks. If it stays queued, another session or a reservation has the device.
