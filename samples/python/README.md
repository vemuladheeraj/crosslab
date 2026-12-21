# Selenium with Python

A pytest test that runs in Chrome and in Firefox. The fixture in `conftest.py` starts a session for each test with the
`crosslab-client` package.

## You need

1. A running CrossLab server ([quick start](../../docs/getting-started.md)).
2. An API key: `crosslab keys create samples --scope sessions:view --scope sessions:create --scope sessions:control --scope runs:view --scope runs:write --days 7`.
3. Python 3.10 or newer.

## Set the server and the key

```powershell
$env:CROSSLAB_URL = "http://localhost:8080"
$env:CROSSLAB_API_KEY = "<your key>"
```

In Bash: `export CROSSLAB_URL=http://localhost:8080 CROSSLAB_API_KEY=<your key>`.

Never write the key into a file of your project.

## Install

```powershell
cd samples/python; python -m venv .venv
```

```powershell
.venv/Scripts/python -m pip install -r requirements.txt
```

On Linux and macOS the interpreter is `.venv/bin/python`.

## Run

```powershell
.venv/Scripts/python -m pytest
```

To group the sessions in a test run and import the results:

```powershell
crosslab exec --run-name "Python sample" --results results.xml -- .venv/Scripts/python -m pytest --junitxml results.xml
```

## What you should see

`2 passed`. With `crosslab exec`, the run shows two passed tests that link to their sessions.

## If it does not work

| Problem | Solution |
| --- | --- |
| 401 or "Set CROSSLAB_API_KEY" | The variable is missing in this terminal, or the key expired. |
| 403 with the name of a scope | Create a key with the scopes above. |
| The session stays queued | Run `crosslab doctor`. The first session also downloads the browser image, which can take minutes. |
| A certificate error | The server has a private authority. Set `SSL_CERT_FILE` and `REQUESTS_CA_BUNDLE` to its `ca.crt`. |
