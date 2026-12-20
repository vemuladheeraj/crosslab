# Getting Started with CrossLab

This guide walks through starting CrossLab on Windows (PowerShell), launching your first browser session (manual, Playwright, or Selenium), viewing evidence, grouping test runs, and shutting everything down cleanly.

---

## 1. Prerequisites

- **Docker Desktop** running with **Linux containers** enabled (Docker Engine 28+ for egress filtering).
- Nothing else is required to run the full stack.
- *(Optional, for local code development)*: .NET 10 SDK and Node.js 22+.

---

## 2. Start CrossLab (Recommended: Docker Compose)

From the repository root (`e:\DheerajProjects\crosslab`):

```powershell
# 1. Create your local environment file (skipped if you already have .env)
if (-not (Test-Path .env)) { Copy-Item .env.example .env }

# 2. Build and start PostgreSQL, API, Dashboard, Node Agent, and Egress Proxy
docker compose up -d --build

# 3. Check that everything is running
docker compose ps
```

Open these URLs:
- **Dashboard:** http://localhost:8080
- **API:** http://localhost:5080
- **Health check:** http://localhost:5080/health/ready
- **Environments list:** http://localhost:5080/api/v1/environments

> **Tip:** If port `5432` is already used by a local PostgreSQL instance, set `POSTGRES_PORT=5433` in `.env` before running `docker compose up`.

---

## 3. Pre-Pull Browser Images (Optional, Saves Wait Time)

Images are a few gigabytes each. Pull the ones you plan to use so your first session starts immediately:

```powershell
# Selenium (supports manual live view + WebDriver)
docker pull selenium/standalone-chrome:159.0.8154.58-chromedriver-159.0.8154.59-grid-4.55.0-20261212
docker pull selenium/standalone-firefox:161.0.1-geckodriver-0.37.1-grid-4.55.0-20261212
docker pull selenium/standalone-edge:4.55.0-20261212

# Playwright (Chromium & Firefox share this single image)
docker pull mcr.microsoft.com/playwright:v1.66.0-noble

# Optional MP4 video recording sidecar for Selenium sessions
docker pull selenium/video:ffmpeg-9.0.3-20261212
```

---

## 4. Run Your First Sessions

### Option A — Manual browser testing (live view)
1. Open http://localhost:8080.
2. Go to **Environments** and wait until Chrome/Firefox/Edge shows **Available** (usually a few seconds after startup).
3. Click **New session**.
4. Choose **Mode: Manual**, optionally check **Record session video (MP4)**, and click **Create session**.
5. Once the status turns **Ready**, the interactive browser appears right inside the dashboard.
6. Use **Screenshot** to capture evidence anytime, and **Stop session** when done to save logs/video and delete the container.

### Option B — Playwright automation (Node.js / TypeScript)
See [docs/playwright.md](playwright.md) for the complete script. Quick flow:
1. `POST http://localhost:5080/api/v1/sessions` with `{ "environmentId": "playwright-chromium", "mode": "Automated" }`.
2. Save the returned `accessToken` and `playwrightUrl` (shown once).
3. Poll `GET /api/v1/sessions/{id}` until `state === "Ready"`.
4. Connect with `chromium.connect(playwrightUrl, { headers: { Authorization: "Bearer " + accessToken } })`.
5. Upload any trace zip with `POST /api/v1/sessions/{id}/artifacts?kind=PlaywrightTrace&fileName=trace.zip`.
6. Stop with `POST /api/v1/sessions/{id}/stop`.

### Option C — Selenium automation (C#)
See [docs/selenium-csharp.md](selenium-csharp.md) for the complete example:
1. Create a session with `{ "environmentId": "chrome", "mode": "Automated" }`.
2. Pass the returned `webDriverUrl` straight to `new RemoteWebDriver(webDriverUrl, new ChromeOptions())`.
3. Calling `driver.Quit()` stops the session, captures the final screenshot & browser console log, and removes the container.

### Option D — Group sessions into a Test Run
1. Go to **Runs** in the dashboard (http://localhost:8080/#/runs) and click **New run**.
2. Fill in name (and optional branch / commit SHA).
3. Select that run when creating sessions (or pass `"testRunId": "<runId>"` via the API).
4. Filter sessions anytime on **Sessions** by **engine**, **browser**, or **state**.
5. Click **Complete run** when finished to record final pass/fail stats.

---

## 5. Testing Localhost / Private Apps From Session Browsers

By default, session browsers can reach **public internet sites only** (private IPs, loopback, and cloud metadata addresses are blocked by `egress-proxy`).

To allow tests to reach an app running on your machine or LAN:
1. Edit `.env`:
   ```ini
   CROSSLAB_EGRESS_ALLOW=host.docker.internal 192.168.1.20
   ```
2. Restart the proxy (when no sessions are running):
   ```powershell
   docker compose up -d egress-proxy
   ```
3. Inside the session browser, open `http://host.docker.internal:<port>` instead of `localhost:<port>`.

---

## 6. Managing Nodes & Evidence

- **Drain / Resume a node:** On **Overview**, click **Drain** on an online node to pause new sessions on it (existing sessions keep running). Click **Resume** to put it back online.
- **Evidence storage:** Stored **locally on-premise** inside the `artifacts` Docker volume (`/var/lib/crosslab-artifacts`). Files are automatically deleted after `Artifacts:RetentionDays` (default: 7 days).
- **Download evidence:** Open any session in **Sessions** → **Evidence** → click **Download** (screenshots, browser console logs, container logs, MP4 videos, Playwright traces, and session metadata JSON).

---

## 7. Run Automated Tests

```powershell
# Real-browser end-to-end tests against Docker Compose
docker compose --profile e2e run --rm --build e2e

# Backend unit & integration tests (runs in .NET 10 Linux SDK container)
docker run --rm -v "${PWD}:/src" -w /src mcr.microsoft.com/dotnet/sdk:10.0 bash -c "dotnet restore CrossLab.slnx && dotnet test CrossLab.slnx -c Release"

# Dashboard checks
cd web/dashboard
npm.cmd run typecheck
npm.cmd test
npm.cmd run build
```

---

## 8. Useful Logs & Troubleshooting

```powershell
# View service logs
docker compose logs -f api node-agent egress-proxy

# Check any session containers still running
docker ps -a --filter label=crosslab.managed=true

# Restart a service after changing .env
docker compose up -d
```

Common issues:
- **Environments show "Unavailable":** Check `docker compose logs node-agent`. Make sure Docker Desktop is using **Linux containers** and Docker Engine is 28+.
- **First session takes a long time:** It's pulling the browser image in the background (wait or pre-pull using step 3).
- **`413` on large video/trace upload:** Make sure you're uploading under the configured limit (`100 MB` default for video/traces, `10 MB` for screenshots/logs).
- More details: [troubleshooting.md](troubleshooting.md) · [api.md](api.md) · [browser-runtime.md](browser-runtime.md) · [progress.md](progress.md).

---

## 9. Stop & Clean Up

```powershell
# Stop CrossLab (keeps database and saved evidence)
docker compose down

# Stop CrossLab AND delete all database data, agent state, and saved evidence
docker compose down -v
```
