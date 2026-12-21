# Running Playwright tests against CrossLab

Each Playwright session runs an isolated `playwright run-server` container (`mcr.microsoft.com/playwright:v1.66.0-noble`) behind CrossLab's `/pw/{sessionId}` WebSocket gateway.

Available environments:
- `playwright-chromium` (Chromium)
- `playwright-firefox` (Firefox)
- `playwright-webkit` (WebKit, the engine of Safari)

Playwright environments support `Automated` mode only.

## Node.js / TypeScript example

```ts
import { chromium } from 'playwright'

const baseUrl = process.env.CROSSLAB_URL ?? 'http://localhost:5080'
// An API key with the sessions scopes, from the dashboard or `crosslab keys create`.
const auth = { Authorization: `Bearer ${process.env.CROSSLAB_API_KEY}` }

// 1. Create a Playwright session (returns accessToken and playwrightUrl once).
const res = await fetch(`${baseUrl}/api/v1/sessions`, {
  method: 'POST',
  headers: { ...auth, 'Content-Type': 'application/json' },
  body: JSON.stringify({
    environmentId: 'playwright-chromium',
    mode: 'Automated',
    testName: 'Example domain smoke test',
  }),
})
if (!res.ok) throw new Error(`Create failed: ${res.status}`)
const { session, accessToken, playwrightUrl } = await res.json()

// 2. Wait until the container is Ready.
while (true) {
  const s = await fetch(`${baseUrl}/api/v1/sessions/${session.id}`, { headers: auth }).then((r) => r.json())
  if (s.state === 'Ready') break
  if (s.state.endsWith('Failed') || ['TimedOut', 'Cancelled'].includes(s.state)) {
    throw new Error(`Session ${s.state}: ${s.failureReason ?? ''}`)
  }
  await new Promise((r) => setTimeout(r, 1000))
}

// 3. Connect over WebSocket using Bearer auth (or ?token=<accessToken>).
const browser = await chromium.connect(playwrightUrl, {
  headers: { Authorization: `Bearer ${accessToken}` },
})
const context = await browser.newContext()
await context.tracing.start({ screenshots: true, snapshots: true })

const page = await context.newPage()
await page.goto('https://example.com')
console.log(await page.title())

// 4. Stop tracing and upload the trace zip as session evidence.
await context.tracing.stop({ path: 'trace.zip' })
await browser.close()

const traceBytes = await import('node:fs/promises').then((fs) => fs.readFile('trace.zip'))
await fetch(`${baseUrl}/api/v1/sessions/${session.id}/artifacts?kind=PlaywrightTrace&fileName=trace.zip`, {
  method: 'POST',
  headers: auth,
  body: traceBytes,
})

// 5. Stop the session so CrossLab removes the container and saves container logs.
await fetch(`${baseUrl}/api/v1/sessions/${session.id}/stop`, { method: 'POST', headers: auth })
```

## Authentication options for `/pw/{sessionId}`

- `Authorization: Bearer <accessToken>` (recommended so tokens never appear in URLs)
- HTTP Basic `<sessionId>:<accessToken>`
- Query string `?token=<accessToken>` (nginx keeps `access_log off` on `/pw/`)

## Test run grouping

Create a test run first with `POST /api/v1/runs`, pass its `id` as `testRunId` when creating sessions, and close it with `POST /api/v1/runs/{id}/complete`.
