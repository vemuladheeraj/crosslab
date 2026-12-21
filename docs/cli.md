# CrossLab command line

`crosslab` creates and inspects sessions, downloads evidence, manages test runs and API keys, and checks
nodes. It is a .NET tool that talks to the public API, so it can do only what the signed-in person or the
API key may do.

## Install

From a CrossLab checkout (the tool is not on a public feed yet):

```powershell
dotnet pack src/Cli/CrossLab.Cli -c Release -o artifacts/cli
dotnet tool install --global --add-source artifacts/cli CrossLab.Cli
crosslab help
```

## Sign in

People sign in with their password; the CLI keeps a refresh token and renews the 15-minute access token
when needed. Scripts and CI use an API key.

```powershell
crosslab login --url https://crosslab.example.com --email you@example.com   # asks for the password
crosslab login --url https://crosslab.example.com                            # asks for an API key
"clk_..." | crosslab login --url https://crosslab.example.com --api-key-stdin
crosslab whoami
crosslab logout
```

The saved login is in `%APPDATA%\CrossLab\cli.json` on Windows, encrypted for your Windows account with
DPAPI. On Linux and macOS it is `~/.config/crosslab/cli.json` (or `$XDG_CONFIG_HOME`), created readable by
you only. Passwords are never stored. `crosslab logout` ends the sign-in on the server too; API keys stay
valid until they are revoked.

Environment variables override the saved login, which is how CI should use the CLI:

| Variable | Meaning |
|---|---|
| `CROSSLAB_URL` | The server. |
| `CROSSLAB_API_KEY` | An API key. Store it as a CI secret. |
| `CROSSLAB_ORGANIZATION` | An organization ID, for people who belong to several. Keys already belong to one. |
| `CROSSLAB_PROJECT` | The project new sessions and runs go to, and the one `sessions list` shows. |
| `CROSSLAB_CONFIG_DIR` | Where the saved login lives. |

## Commands

```text
crosslab status                                   sessions, nodes and devices at a glance
crosslab orgs | orgs use <name>                   organizations you belong to
crosslab projects | projects use <name|none>
crosslab envs                                     browsers and engines, and whether a node can run them
crosslab nodes | nodes show <id> | nodes diagnose
crosslab devices                                  Android emulators and who uses them
crosslab sessions [--state Running] [--engine Android]
crosslab sessions create chrome --name "checkout" --tag smoke --wait
crosslab sessions create android --avd crosslab_pixel_36 --wait
crosslab sessions create chrome --network slow-3g --capture-network
crosslab sessions show|wait|stop|events <id>
crosslab artifacts <session> | artifacts download <session> [<artifact>] --out evidence
crosslab runs | runs create <name> --branch main | runs complete <id> --status Completed
crosslab keys | keys create ci --scope sessions:create --scope sessions:view --days 90 | keys revoke <id>
```

Add `--json` to any command for machine-readable output. `sessions create` prints the WebDriver and
Playwright addresses: they contain the session's secret, so keep them out of logs (in GitHub Actions,
mask them with `::add-mask::`).

Exit codes: 0 done, 1 failed, 2 usage error, 3 not signed in or credential rejected, 4 not allowed, 5 not found.

## API keys and scopes

A key can do at most what its creator's role allows, intersected with the scopes chosen for it, and can be
limited to one project. Useful sets:

| Use | Scopes |
|---|---|
| Run tests in CI | `sessions:create sessions:view sessions:control runs:view runs:write` |
| Read-only dashboards | `sessions:view runs:view nodes:view` |
| Fleet monitoring | `nodes:view` |

Keys are shown once when created. Revoke a leaked key with `crosslab keys revoke <id>` or on the
dashboard's API keys page; it stops working at once.

## CI

[examples/github-actions.yml](examples/github-actions.yml) opens a test run, starts a browser, runs a
Selenium suite against it, downloads the evidence and closes the run. The same steps work in any CI system
that can run `dotnet`.
