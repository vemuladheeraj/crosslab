# crosslab-client

Python client for [CrossLab](https://github.com/vemuladheeraj/crosslab), the self-hosted browser and Android test lab. It
starts sessions, collects evidence and reports test runs. Drive the browser or device itself with Selenium, Playwright or
Appium.

Needs Python 3.10 or newer. The package is typed. It has the same version number as the CrossLab release it was made for
and works with that and later minor releases.

```python
from crosslab_client import CrossLab
from selenium import webdriver

with CrossLab() as crosslab:  # Reads CROSSLAB_URL and CROSSLAB_API_KEY.
    run = crosslab.runs.create("Checkout", branch="main")
    with crosslab.sessions.start("chrome", test_run_id=run.id, test_name="Buys a book", record_video=True) as session:
        driver = webdriver.Remote(session.web_driver_url, options=webdriver.ChromeOptions())
        driver.get("https://example.com")
        driver.quit()
    crosslab.runs.complete(run.id)  # Failed if a session or an imported test failed.
```

Leaving the `with` block stops the session, also when the test fails. `session.web_driver_url` and
`session.playwright_headers` contain the session's credential. Do not log them; the client's own objects and errors leave them
out.

`AsyncCrossLab` has the same methods for asyncio: `async with AsyncCrossLab() as crosslab: await crosslab.sessions.list()`.

## API keys

Create a key on the dashboard's API keys page or with `crosslab keys create`. The example needs the scopes
`sessions:view`, `sessions:create`, `sessions:control` and `runs:write`.

## Errors

| Error | Meaning |
| --- | --- |
| `CrossLabValidationError` | A field is wrong; see `errors` |
| `CrossLabAuthenticationError` | The key is wrong, revoked or expired |
| `CrossLabPermissionError` | The key lacks a scope |
| `CrossLabNotFoundError` | It does not exist, or the key may not see it |
| `CrossLabConflictError` | The current state does not allow it |
| `CrossLabRateLimitError` | Too many requests or sessions; see `retry_after` |
| `CrossLabSessionError` | A session ended or was not ready in time; see `session` |
| `CrossLabConnectionError` | CrossLab cannot be reached, or did not answer in time |

All derive from `CrossLabError`. Reads are repeated up to three times after a broken connection, `429`, `502` or `503`.
Changes are never repeated, because a session could then be started twice.

## More

- With Playwright: `chromium.connect(session.playwright_url, headers=session.playwright_headers)`.
- `sessions.list` and `runs.list` return one page; `for s in crosslab.sessions.list_all(state="Failed")` reads all of them.
- `runs.import_results(run.id, "results.xml")` imports JUnit, NUnit, TRX or Playwright JSON reports.
- `artifacts.download(session_id, artifact_id, "video.mp4")` saves a file.
- Pass `http_client=httpx.Client(...)` for a proxy or a private certificate authority.
