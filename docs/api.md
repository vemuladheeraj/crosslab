# API reference (v1)

Errors use RFC 7807 problem details. There is no user authentication yet; see [SECURITY.md](../SECURITY.md).

## Public

| Method | Route | Result |
|---|---|---|
| GET | `/health/live`, `/health/ready` | Health |
| GET | `/api/v1/system/info` | Name, version, environment |
| GET | `/api/v1/nodes`, `/api/v1/nodes/{id}` | Nodes |
| POST | `/api/v1/nodes/{id}/drain`, `/api/v1/nodes/{id}/undrain` | Pause or resume scheduling on a node |
| GET | `/api/v1/environments` | Browser catalogue with availability (`Selenium` and `Playwright`) |
| GET | `/api/v1/sessions` | Latest sessions, newest first; optional `?state=`, `?browser=`, `?engine=`, `?testRunId=`, `?limit=` |
| POST | `/api/v1/sessions` | `201` with the session, `accessToken`, `webDriverUrl` (Selenium) and `playwrightUrl` (Playwright). Android sessions have a `webDriverUrl` for Appium when a node offers Appium |
| GET | `/api/v1/sessions/{id}` | One session, or `404` |
| POST | `/api/v1/sessions/{id}/stop` | The session. Safe to repeat |
| GET | `/api/v1/sessions/{id}/events` | Lifecycle history |
| GET | `/api/v1/sessions/{id}/artifacts` | Evidence metadata with SHA-256 |
| POST | `/api/v1/sessions/{id}/artifacts?kind=…&fileName=…` | Upload evidence (e.g. `PlaywrightTrace`, `Screenshot`, `Video`) |
| GET | `/api/v1/sessions/{id}/artifacts/{artifactId}` | Download |
| POST | `/api/v1/sessions/{id}/screenshots` | Take a screenshot; `409` if there is no live browser or driver |
| GET | `/api/v1/sessions/{id}/connection` | `viewerPath` (ticket valid 5 minutes) and `viewerPassword`; `409` if not live |
| WS | `/api/v1/sessions/{id}/viewer?ticket=…` | Live view (RFB over WebSocket) |
| WS | `/pw/{sessionId}?token=…` | Playwright remote server WebSocket (also accepts `Authorization: Bearer` or Basic) |
| any | `/wd/hub/…` | WebDriver, HTTP Basic `sessionId:accessToken` |
| GET | `/api/v1/runs`, `/api/v1/runs/{id}` | Test run history and session breakdown |
| POST | `/api/v1/runs` | Create a test run (`name`, optional `branch`, `commitSha`, `externalId`, `tags`) |
| POST | `/api/v1/runs/{id}/complete` | Complete a test run (optional `status`, `summary`) |

Create request:

```json
{ "environmentId": "chrome", "mode": "Manual", "timeoutMinutes": 30, "cpu": 2, "memoryMb": 2048, "recordVideo": false, "testRunId": null, "testName": null, "tags": [] }
```

`mode` is `Manual` or `Automated` (Playwright supports `Automated` only). The last seven fields are optional (timeout 1–240, CPU 0.5–8, memory 1024–16384).

For an Android emulator use `"environmentId": "android"`, `"mode": "Automated"` and `"avdName"`. The session then has an `android` object (`avdName`, `emulatorInstanceId`, `adbSerial`); see [android-emulator.md](android-emulator.md#android-sessions).

## Node agents

| Method | Route | Auth |
|---|---|---|
| POST | `/api/v1/nodes/register` | `X-CrossLab-Registration-Token` |
| POST | `/api/v1/nodes/{id}/heartbeat` | `Authorization: Bearer <node secret>` |
| POST | `/api/v1/nodes/{id}/sessions/sync` | `Authorization: Bearer <node secret>` |
| POST | `/api/v1/nodes/{id}/sessions/{sessionId}/artifacts?kind=…&fileName=…` | `Authorization: Bearer <node secret>` |

## Session states

`Requested → Queued → Allocating → Starting → Ready → Running → Stopping → CollectingEvidence → Completed`

Failures: `AllocationFailed`, `StartupFailed`, `ExecutionFailed`, `TimedOut`, `Cancelled` (stopped before it was ready).

`cleanupState` is `Pending` until the node confirms the container or emulator is gone, then `Done`.
