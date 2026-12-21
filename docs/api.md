# REST API

The dashboard's **API reference** page lists every operation with its fields, and lets you try it as yourself. The same description is in
[api/openapi.v1.json](api/openapi.v1.json) and, for signed-in callers, at `/openapi/v1.json`. A test keeps both equal to the code.

## Sign in

Send an API key with every request:

```sh
curl -H "Authorization: Bearer $CROSSLAB_API_KEY" https://lab.example.com/api/v1/sessions
```

A key belongs to one organization and has scopes ([useful sets](cli.md#api-keys)). The dashboard uses cookies instead, and then changes need the header
`X-CrossLab-Csrf: 1`. People in several organizations choose one with the header `X-CrossLab-Organization`.

## Start a session

```sh
curl -X POST https://lab.example.com/api/v1/sessions \
  -H "Authorization: Bearer $CROSSLAB_API_KEY" -H "Content-Type: application/json" \
  -d '{"environmentId": "chrome", "mode": "Automated", "testName": "Checkout"}'
```

The answer has the `session` and, this one time only, its addresses and token:

| Field | For |
| --- | --- |
| `webDriverUrl` | Selenium, and Appium with `"environmentId": "android"` and an `avdName` |
| `playwrightUrl` | Playwright. Send the header `Authorization: Bearer <accessToken>` when you connect. |

Then:

1. Ask for `GET /api/v1/sessions/{id}` until `state` is `Ready`.
2. Connect your test.
3. `POST /api/v1/sessions/{id}/stop`. A Selenium test's `quit` does the same.
4. Wait until `cleanupState` is `Done`, and read `GET /api/v1/sessions/{id}/artifacts`.

## Session states

`Requested → Queued → Allocating → Starting → Ready → Running → Stopping → CollectingEvidence → Completed`

Other ends: `AllocationFailed` (no node had room), `StartupFailed`, `ExecutionFailed`, `TimedOut`, and `Cancelled` (stopped before it was ready).
`failureReason` says why, and `GET /api/v1/sessions/{id}/events` lists each step.

## Errors

Errors are [problem details](https://www.rfc-editor.org/rfc/rfc9457) in JSON. `detail` is written for people, and `errors` names wrong fields.

| Status | Meaning |
| --- | --- |
| 400 | A field is wrong |
| 401 | The credential is missing, expired or revoked |
| 403 | The key or role lacks a permission |
| 404 | It does not exist, or you may not see it |
| 409 | The current state does not allow it |
| 429 | Too many requests, or a quota is reached. `Retry-After` says when to try again. |
| 502, 503 | A node or a part of the server is not available |

## Pages and limits

- `GET /sessions` and `GET /runs` return the newest first. For the next page, pass the last item's `createdAt` or `startedAt` as `before`. Test results use
  `offset` and `limit`.
- A credential may send 1200 requests a minute. Sign-in is limited to 20 attempts a minute for each address.
- Uploads: 10 MB for screenshots and logs, 100 MB for videos and traces, 20 MB for test reports.

## Versions and changes

The version in the path, `/api/v1`, changes only for breaking changes. We do not plan a second one.

**These can happen at any time**: new operations, new optional request fields, new response fields, new values in open lists such as artifact kinds, and
clearer messages. Ignore fields that you do not know.

**These are breaking**: removing or renaming something, a new required field, another type or meaning, or a stricter permission.

- From 1.0 on, breaking changes need a new major version. What will go is marked as deprecated in the OpenAPI document and the changelog at least
  one minor version and three months before.
- Before 1.0, a new minor version may break something. The changelog says so and tells what to do.
- Security problems are fixed at once, even if that breaks something.

An older SDK works with a newer server under the same rules.

## Not for clients

Node agents use operations under `/api/v1/nodes/{id}` with their own secret. They are not in the OpenAPI document and can change in any version.
