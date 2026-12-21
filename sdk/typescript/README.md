# @crosslab/client

TypeScript and JavaScript client for [CrossLab](https://github.com/vemuladheeraj/crosslab), the self-hosted browser and
Android test lab. It starts sessions, collects evidence and reports test runs. Drive the browser or device itself with
Playwright, Selenium or Appium.

Needs Node.js 20 or newer and has no dependencies. It is an ES module. The package has the same version number as the
CrossLab release it was made for and works with that and later minor releases.

```ts
import { CrossLab } from "@crosslab/client";
import { chromium } from "playwright";

const crosslab = new CrossLab(); // Reads CROSSLAB_URL and CROSSLAB_API_KEY.
const run = await crosslab.runs.create({ name: "Checkout", branch: "main" });
const session = await crosslab.sessions.start({
  environmentId: "playwright-chromium", mode: "Automated", testRunId: run.id, testName: "Buys a book",
});
try {
  const browser = await chromium.connect(session.playwrightUrl!, { headers: session.playwrightHeaders });
  const page = await browser.newPage();
  await page.goto("https://example.com");
  await browser.close();
} finally {
  await session.stop();
}
await crosslab.runs.complete(run.id); // Failed if a session or an imported test failed.
```

Use the Playwright version that the environment names, because client and server must match.
`session.playwrightHeaders` and `session.webDriverUrl` contain the session's credential. Do not log them; the client's own
objects and errors leave them out.

## API keys

Create a key on the dashboard's API keys page or with `crosslab keys create`. The example needs the scopes
`sessions:view`, `sessions:create`, `sessions:control` and `runs:write`. Do not use this package in a web page: the key
would be public.

## Errors

| Error | Meaning |
| --- | --- |
| `CrossLabValidationError` | A field is wrong; see `errors` |
| `CrossLabAuthenticationError` | The key is wrong, revoked or expired |
| `CrossLabPermissionError` | The key lacks a scope |
| `CrossLabNotFoundError` | It does not exist, or the key may not see it |
| `CrossLabConflictError` | The current state does not allow it |
| `CrossLabRateLimitError` | Too many requests or sessions; see `retryAfterSeconds` |
| `CrossLabSessionError` | A session ended or was not ready in time; see `session` |
| `CrossLabConnectionError` | CrossLab cannot be reached, or did not answer within `timeoutMs` |

All derive from `CrossLabError`. Reads are repeated up to three times after a broken connection, `429`, `502` or `503`.
Changes are never repeated, because a session could then be started twice.

## More

- Every method takes `{ signal }` as its last argument to cancel it.
- `sessions.list` and `runs.list` return one page; `for await (const s of crosslab.sessions.listAll())` reads all of them.
- `runs.importResults(run.id, await openAsBlob("results.xml"))` imports JUnit, NUnit, TRX or Playwright JSON reports.
- `artifacts.download(sessionId, artifactId, path)` saves a video, screenshot or log.
