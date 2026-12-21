# Selenium with Java

A JUnit test that knows nothing of CrossLab but the address of a browser. `crosslab exec` starts the session, passes the address
on, and collects results and evidence. This way works for every language, and there is no Java SDK.

## You need

1. A running CrossLab server ([quick start](../../docs/getting-started.md)).
2. An API key: `crosslab keys create samples --scope sessions:view --scope sessions:create --scope sessions:control --scope runs:view --scope runs:write --days 7`.
3. JDK 17 or newer and Maven 3.9 or newer.
4. The `crosslab` command ([installation](../../docs/cli.md)).

## Set the server and the key

```powershell
$env:CROSSLAB_URL = "http://localhost:8080"
$env:CROSSLAB_API_KEY = "<your key>"
```

In Bash: `export CROSSLAB_URL=http://localhost:8080 CROSSLAB_API_KEY=<your key>`.

Never write the key into a file of your project.

## Install

Maven downloads the libraries on the first run.

## Run

```powershell
cd samples/java
```

```powershell
crosslab exec chrome --run-name "Java sample" --results target/surefire-reports/*.xml --evidence evidence -- mvn test
```

## What you should see

Maven reports one passed test. The command then stops the session, saves its evidence in `evidence`, and prints
`1 passed, 0 failed`. The command ends with Maven's exit code.

One session is one browser: Selenium allows one WebDriver session at a time in it. Suites whose tests run at the same time should
start a session per test over the [REST API](../../docs/api.md).

## If it does not work

| Problem | Solution |
| --- | --- |
| 401 or "Set CROSSLAB_API_KEY" | The variable is missing in this terminal, or the key expired. |
| 403 with the name of a scope | Create a key with the scopes above. |
| The session stays queued | Run `crosslab doctor`. The first session also downloads the browser image, which can take minutes. |
| A certificate error | The server has a private authority. Import its `ca.crt` with `keytool -importcert -cacerts -file ca.crt -alias crosslab`. |
