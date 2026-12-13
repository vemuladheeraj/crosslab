# API reference (v1)

Errors use RFC 7807 problem details. There is no user authentication yet; see [SECURITY.md](../SECURITY.md).

## Public

| Method | Route | Result |
|---|---|---|
| GET | `/health/live`, `/health/ready` | Health |
| GET | `/api/v1/system/info` | Name, version, environment |
| GET | `/api/v1/nodes`, `/api/v1/nodes/{id}` | Nodes |
| GET | `/api/v1/environments` | Browser catalogue with availability |
| GET | `/api/v1/sessions` | Latest 200 sessions, newest first |
| POST | `/api/v1/sessions` | `201` with the session, `accessToken` and `webDriverUrl` (shown once). `400` invalid, `429` too many active sessions |
| GET | `/api/v1/sessions/{id}` | One session, or `404` |
| POST | `/api/v1/sessions/{id}/stop` | The session. Safe to repeat |
| GET | `/api/v1/sessions/{id}/events` | Lifecycle history |
| GET | `/api/v1/sessions/{id}/artifacts` | Evidence metadata with SHA-256 |
| GET | `/api/v1/sessions/{id}/artifacts/{artifactId}` | Download |
| POST | `/api/v1/sessions/{id}/screenshots` | Take a screenshot; `409` if there is no live browser or driver |
| GET | `/api/v1/sessions/{id}/connection` | `viewerPath` (ticket valid 5 minutes) and `viewerPassword`; `409` if not live |
| WS | `/api/v1/sessions/{id}/viewer?ticket=…` | Live view (RFB over WebSocket) |
| any | `/wd/hub/…` | WebDriver, HTTP Basic `sessionId:accessToken` |

Create request:

```json
{ "environmentId": "chrome", "mode": "Manual", "timeoutMinutes": 30, "cpu": 2, "memoryMb": 2048 }
```

`mode` is `Manual` or `Automated`. The last three fields are optional (timeout 1–240, CPU 0.5–8, memory 1024–16384).

## Node agents

| Method | Route | Auth |
|---|---|---|
| POST | `/api/v1/nodes/register` | `X-CrossLab-Registration-Token` |
| POST | `/api/v1/nodes/{id}/heartbeat` | `Authorization: Bearer <node secret>` |
| POST | `/api/v1/nodes/{id}/sessions/sync` | `Authorization: Bearer <node secret>` |

## Session states

`Requested → Queued → Allocating → Starting → Ready → Running → Stopping → CollectingEvidence → Completed`

Failures: `AllocationFailed`, `StartupFailed`, `ExecutionFailed`, `TimedOut`, `Cancelled` (stopped before it was ready).

`cleanupState` is `Pending` until the node confirms the container is gone, then `Done`.
