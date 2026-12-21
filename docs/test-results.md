# Test results

CrossLab knows whether a session worked, not whether your test passed. Import your test runner's report to see that.

| Format | Written by |
| --- | --- |
| JUnit XML | pytest, Maven, Gradle, Jest, and most others |
| NUnit 3 XML | NUnit |
| TRX | `dotnet test --logger trx` |
| Playwright JSON | Playwright's `json` reporter |

## Import

`crosslab exec --results <file>` does it after the tests. By hand:

```powershell
crosslab runs import <run> results.xml
```

You can also use a run's page on the dashboard, `runs.importResults` in the SDKs, or `POST /api/v1/runs/{id}/results`. A run accepts several reports, for
example one per browser. The same file twice counts once. A report can have 20 MB and 20,000 tests.

## Link a test to its session

Then a failed test leads to its video, screenshots and logs. Any one of these works:

- **Printed line**: `crosslab-session: <session id>` in the test's output. All SDKs have it ready as `reportLine`.
- **JUnit property**: `crosslab.session`. In pytest: `record_property("crosslab.session", session.id)` with `junit_family = xunit1`.
- **Playwright annotation**: of type `crosslab-session`.

A session of another organization is ignored.

## Read and compare

The run's page lists failures first, with message and stack trace, and filters by outcome and text. **Compare with…** shows what changed since another run:
new failures, still failing, fixed, added and removed tests.

```powershell
crosslab runs compare <earlier run> <later run>
```

Failures get a category such as assertion, timeout or connection. It comes from the message's wording and is a hint, not a diagnosis.

## When a run fails

`crosslab runs complete` without a status marks the run as failed if an imported test or a session failed. A run without a report says so, and never
shows guessed test numbers.
