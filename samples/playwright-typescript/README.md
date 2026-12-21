# Playwright with TypeScript

A Playwright test whose browser runs in CrossLab. `tests/crosslab.ts` replaces the `page` fixture, so the tests themselves stay
ordinary Playwright tests.

## You need

1. A running CrossLab server ([quick start](../../docs/getting-started.md)).
2. An API key: `crosslab keys create samples --scope sessions:view --scope sessions:create --scope sessions:control --scope runs:view --scope runs:write --days 7`.
3. Node.js 22 or newer.
4. The Playwright version of the server's environment, 1.66. Client and server must match; `crosslab environments` shows it.

## Set the server and the key

```powershell
$env:CROSSLAB_URL = "http://localhost:8080"
$env:CROSSLAB_API_KEY = "<your key>"
```

In Bash: `export CROSSLAB_URL=http://localhost:8080 CROSSLAB_API_KEY=<your key>`.

Never write the key into a file of your project.

## Install

```powershell
npm --prefix sdk/typescript ci
```

```powershell
npm --prefix sdk/typescript run build
```

```powershell
cd samples/playwright-typescript; npm install
```

In your own project, `npm install @crosslab/client` replaces the first two commands. No browser has to be installed.

## Run

```powershell
npm test
```

To group the sessions in a test run and import the results:

```powershell
crosslab exec --run-name "Playwright sample" --results results.json -- npm test
```

## What you should see

Two tests pass, one per browser. With `crosslab exec`, the run shows two passed tests that link to their sessions.

## If it does not work

| Problem | Solution |
| --- | --- |
| 401 or "Set CROSSLAB_API_KEY" | The variable is missing in this terminal, or the key expired. |
| 403 with the name of a scope | Create a key with the scopes above. |
| The session stays queued | Run `crosslab doctor`. The first session also downloads the browser image, which can take minutes. |
| A certificate error | The server has a private authority. Set `NODE_EXTRA_CA_CERTS` to its `ca.crt`. |
