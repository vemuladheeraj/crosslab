# Your first sessions

You need a running CrossLab ([install it](installation.md)). The examples use http://localhost:8080; use your own address if it differs.

The dashboard's **Getting started** page lists the same steps and shows which ones are done.

## Use a browser by hand

1. Open **Browsers**. Chrome shows *Available* when a node can run it.
2. Choose **Start** next to Chrome, keep the mode **Manual**, and start the session.
3. Wait for *Ready*. The first start downloads the browser image, which can take minutes. Then use the browser in the page.
4. **Screenshot** saves a picture. **Stop session** ends it and saves the logs. Find both under **Files**.

[More about manual testing](manual-testing.md)

## Run an automated test

Create a key on **API keys**. The permissions that automated tests need are already chosen. The key is shown once.

```powershell
$env:CROSSLAB_URL = "http://localhost:8080"
$env:CROSSLAB_API_KEY = "<your key>"
```

Start with a finished sample, for example [Selenium with C#](../samples/selenium-csharp):

```powershell
crosslab exec --run-name "First run" --results samples/selenium-csharp/TestResults/*.trx -- dotnet test samples/selenium-csharp --logger trx
```

The run on **Test runs** now shows two passed tests, each with a link to its session and evidence.
[Playwright, Python and Java](../samples/README.md) work the same way.

## Start an Android emulator

The Compose stack's own node runs browsers only. Emulators need an agent that runs directly on Windows or Linux, with:

- hardware virtualization: the Windows Hypervisor Platform, or `/dev/kvm`
- the Android SDK with an emulator and at least one [virtual device](android-avd.md)
- [Appium with the UiAutomator2 driver](android-appium.md)

Pair the agent with a code from `crosslab nodes pair` ([Linux](linux-node.md)). Then:

1. Open **Android devices**. The device shows *Free*.
2. Choose **New Android session**. Booting takes one to several minutes.
3. Use the screen in the page, install an APK, or connect the Appium address. The [Appium sample](../samples/appium-python) does the last two.

If the device is missing, `crosslab doctor` or the **Diagnostics** page says what the node lacks.

## Test an application on your own computer

Browsers in sessions reach public addresses only. To let them reach your computer or a server in your network, name the hosts in `.env`:

```ini
CROSSLAB_EGRESS_ALLOW=host.docker.internal 192.168.1.20
```

Apply it while no session runs, with `docker compose up -d egress-proxy`. In the session, open `http://host.docker.internal:<port>` instead of `localhost`.

## Next

[Templates](templates.md) · [Test results](test-results.md) · [CI systems](ci.md) · [Troubleshooting](troubleshooting.md)
