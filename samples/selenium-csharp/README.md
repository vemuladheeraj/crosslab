# Selenium with C#

An xUnit test that runs in Chrome and in Firefox, each in its own session. It uses the `CrossLab.Client` package to start them.

## You need

1. A running CrossLab server ([quick start](../../docs/getting-started.md)).
2. An API key: `crosslab keys create samples --scope sessions:view --scope sessions:create --scope sessions:control --scope runs:view --scope runs:write --days 7`.
3. The .NET 10 SDK.

## Set the server and the key

```powershell
$env:CROSSLAB_URL = "http://localhost:8080"
$env:CROSSLAB_API_KEY = "<your key>"
```

In Bash: `export CROSSLAB_URL=http://localhost:8080 CROSSLAB_API_KEY=<your key>`.

Never write the key into a file of your project.

## Install

```powershell
dotnet restore samples/selenium-csharp
```

## Run

```powershell
dotnet test samples/selenium-csharp
```

To group the sessions in a test run and import the results:

```powershell
crosslab exec --run-name "Selenium sample" --results samples/selenium-csharp/TestResults/*.trx -- dotnet test samples/selenium-csharp --logger trx
```

## What you should see

Two tests pass. The dashboard lists two sessions named "Sign up in …" with a console log and a screenshot each. With
`crosslab exec`, the run shows two passed tests that link to their sessions.

## If it does not work

| Problem | Solution |
| --- | --- |
| 401 or "Set CROSSLAB_API_KEY" | The variable is missing in this terminal, or the key expired. |
| 403 with the name of a scope | Create a key with the scopes above. |
| The session stays queued | Run `crosslab doctor`. The first session also downloads the browser image, which can take minutes. |
| A certificate error | The server has a private authority. Add its `ca.crt` to the trusted roots of your computer. |
