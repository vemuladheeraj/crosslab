# Command line

`crosslab` installs and looks after a CrossLab server, and works with its sessions, runs and nodes. It uses the public API, so it can do only what
the signed-in person or key may do. [How to install it](installation.md#get-the-command)

`crosslab help` lists every command and option.

## Sign in

```powershell
crosslab login --url https://lab.example.com --email you@example.com
```

```powershell
crosslab login --url https://lab.example.com
```

The first asks for your password, the second for an API key. `--password-stdin` and `--api-key-stdin` read them from another program.
`--ca-certificate ca.crt` trusts a private authority.

The login is saved in `%APPDATA%\CrossLab\cli.json` on Windows, encrypted for your account, or in `~/.config/crosslab/cli.json` on Linux and macOS,
readable by you only. Passwords are never saved. `crosslab logout` ends the sign-in on the server too; an API key stays valid until it is revoked.

Variables override the saved login:

| Variable | Meaning |
| --- | --- |
| `CROSSLAB_URL` | The server |
| `CROSSLAB_API_KEY` | An API key |
| `CROSSLAB_ORGANIZATION` | An organization's ID, for people in several. A key already belongs to one. |
| `CROSSLAB_PROJECT` | The project of new sessions and runs |
| `CROSSLAB_CA_CERTIFICATE` | A private authority's certificate |
| `CROSSLAB_CONFIG_DIR` | Where the login is saved |

## Run tests

```powershell
crosslab exec chrome --results results.xml --evidence evidence -- npm test
```

This opens a test run, starts Chrome, waits for it, and runs your command with:

| Variable | Content |
| --- | --- |
| `CROSSLAB_WEBDRIVER_URL`, `SELENIUM_REMOTE_URL` | The address for Selenium and Appium |
| `CROSSLAB_PLAYWRIGHT_URL`, `CROSSLAB_PLAYWRIGHT_TOKEN` | The address for Playwright, and the token for its `Authorization: Bearer` header |
| `CROSSLAB_SESSION`, `CROSSLAB_RUN` | The IDs of the session and the run |

Afterwards, also when the tests fail or you press Ctrl+C, it stops the session, saves the evidence, imports the reports that the command wrote,
and closes the run. It ends with your command's exit code.

- Leave out `chrome` if your tests start their own sessions. Pass them `CROSSLAB_RUN`.
- `--template checkout-de` starts a [template](templates.md) instead.
- `--results` accepts patterns such as `"results/**/*.xml"` and can be repeated. Files from before the command are ignored.
- In CI, the branch and commit are taken from the system's variables.

## Work with sessions

```powershell
crosslab sessions create chrome --screen 1600x900 --time-zone Europe/Berlin --wait
```

```powershell
crosslab sessions create android --avd pixel_8 --wait
```

```powershell
crosslab sessions list --state Running
```

```powershell
crosslab artifacts download <session> --out evidence
```

`sessions create` prints the session's addresses. They contain its secret, so keep them out of logs.

## Look after a server

| Command | Does |
| --- | --- |
| `crosslab setup` | [Installs or repairs](installation.md) |
| `crosslab doctor` | Checks this computer, the connection and the nodes, and says how to fix problems |
| `crosslab backup --out D:/backups` | Saves the database and the evidence |
| `crosslab upgrade` | Backs up, then [upgrades](upgrading.md) |
| `crosslab restore <backup>` | Replaces the data with a backup's |
| `crosslab support-bundle` | Writes versions, node states and failures for a bug report, without secrets |
| `crosslab nodes pair` | Prints a one-time code for a new node |

`setup`, `backup`, `upgrade` and `restore` work in the installation's folder, or with `--directory`.

## Scripts

Every command accepts `--json`. The result goes to standard output. Problems go to standard error:

```json
{"error": {"code": "not-found", "exitCode": 5, "message": "Session not found."}}
```

| Exit code | Meaning |
| --- | --- |
| 0 | Done |
| 1 | Failed, or `doctor` found an error |
| 2 | Wrong usage |
| 3 | Not signed in, or the credential was refused |
| 4 | Not allowed |
| 5 | Not found |
| 6 | The server cannot be reached |
| 7 | A limit is reached: too many requests or sessions |
| 130 | Cancelled |

## Completion

```powershell
crosslab completion powershell | Out-String | Invoke-Expression
```

Put the line into your `$PROFILE` to keep it. For Bash: `source <(crosslab completion bash)`. Zsh and Fish work too.

## API keys

A key can do at most what its creator may do, limited to its scopes and, if you choose, to one project.

| Use | Scopes |
| --- | --- |
| Automated tests and CI | `sessions:view sessions:create sessions:control runs:view runs:write` |
| Reading only | `sessions:view runs:view nodes:view` |

```powershell
crosslab keys create ci --scope sessions:view --scope sessions:create --scope sessions:control --scope runs:view --scope runs:write --days 90
```

The key is shown once. `crosslab keys revoke <id>` ends it at once.

## Privacy

The command contacts only your server. `crosslab version --check` also asks GitHub for the latest release.
