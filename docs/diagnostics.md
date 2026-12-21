# Debugging and network diagnostics

> For problems with the installation itself, use `crosslab doctor` or the dashboard's **Diagnostics** page. This page is about debugging the pages and apps that you test.

What CrossLab records and lets you change while a session runs, and what it deliberately does not do.
Status labels: **live validated** (seen working on real browsers or a real emulator), **tested**
(automated tests only), **not built**.

## Browser network diagnostics

| Feature | Engines | How | Status |
|---|---|---|---|
| Network log (requests, responses, redirects, failures, timings) | Chrome, Edge | `captureNetwork: true` on create; saved as a `NetworkLog` artifact (JSON) when the session ends | tested; live run pending in the release gate |
| Throttling profiles `slow-3g`, `fast-3g`, `slow-4g` | Chrome, Edge (WebDriver) | `networkProfile` on create, or `PUT /api/v1/sessions/{id}/network` while running | tested |
| Offline | Chrome, Edge | profile `offline` | tested |
| Browser console log | Chrome, Edge, Firefox | always; `BrowserLog` artifact | live validated (Phase 3) |
| Playwright traces (network, DOM, screenshots) | Playwright engines | the test records the trace and uploads it; `PlaywrightTrace` artifact | live validated (Phase 3) |
| Downloads | Selenium engines | files the browser downloaded are saved as `Download` artifacts, 25 MB total | tested |

**What a network log holds.** For each request: method, URL, resource type, status, MIME type, timing, size, redirect chain and failure text, and header names. Only well-known harmless headers (an allow-list such as `content-type`, `cache-control`, `server`) keep their values. **What it never holds:** request or response bodies, the value of any other header (so `Authorization`, `Cookie`, `Set-Cookie` and custom API-key headers read `[redacted]`), user-info in URLs, and query values other than short numbers. Capture is off unless asked for.
Firefox has no performance log, so it cannot capture or throttle (the API refuses those options for it
rather than silently doing nothing).

## Android diagnostics

| Feature | How | Status |
|---|---|---|
| Live screen with touch, swipe, drag, long press, keys, text, rotation | Session page, or `POST /android/stream` for a ticket | live validated against an API 36 emulator (H.264 and PNG) |
| Device facts: model, Android version, API level, ABI, screen size and density, rotation, TV or phone, airplane mode, time zone, locale, battery, focused app, installed third-party apps | `GET /api/v1/sessions/{id}/android/device` | live validated |
| Network profile (speed, latency, offline) | `PUT /android/device` with `networkProfile` | live validated (`emu network speed/delay`, airplane mode) |
| GPS location | `latitude` and `longitude` | live validated (`emu geo fix`) |
| Time zone | `timeZone` (IANA name); the result reports the zone Android actually took | live validated |
| App language | `locale` with `packageName` (Android 13+ per-app languages) | live validated |
| UI hierarchy | `GET /android/ui` (XML), or `POST /android/ui` to save it as evidence; uses Appium's page source when a client session is live, otherwise `uiautomator dump` | live validated |
| Logcat, Appium log, emulator log, screenshots, screen recording | evidence collected at the end; screenshots on demand | live validated (Phase 4) |
| App install, launch, stop, uninstall, inspect | `POST /android/apps` and the app routes | live validated (Phase 4) |

Every change is checked against a fixed list of values (no free-form shell text reaches the device),
needs control of the session, and is recorded as a `DeviceChanged` session event.

## Not built, by decision

- **Android request-level network inspection.** Seeing an app's HTTP requests needs a proxy with a
  trusted CA on the device (HTTPS interception). That breaks certificate pinning and the trust model
  of the emulator, so it is left as a future, opt-in extension.
- **HTTPS MITM and Frida.** Not offered. Both give code or traffic control far beyond a session's
  scope. A future extension would need a separate, per-organization switch, a dedicated node pool and
  an audit trail.
- **WebView DevTools.** Debuggable WebViews expose a DevTools socket over ADB. Forwarding it to the
  browser would need a per-session, authenticated CDP proxy confined to that socket. Not built; the
  UI hierarchy and Appium's context switching (`NATIVE_APP` / `WEBVIEW_*`) are the supported path.
- **Raw ADB, emulator console and gRPC.** Never exposed to clients, the dashboard, the CLI or MCP.
- **Browser BiDi and CDP sockets** (`se:cdp`, `webSocketUrl`). Not routed through the gateway; removed from
  returned capabilities.
- **Non-ASCII text input** on Android (`adb shell input text` limitation). Use Appium `sendKeys` instead.
- **Physical devices.** Only emulators are supported and validated.
