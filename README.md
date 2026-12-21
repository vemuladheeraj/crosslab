<p align="center">
  <img src="docs/images/logo.png" alt="CrossLab: self-hosted device and browser testing" width="480" />
</p>

# CrossLab

CrossLab is an open-source test lab that you run on your own computers. It gives people and automated tests isolated browsers and
Android emulators, and keeps the evidence of what happened.

It does not replace your tools. Your Selenium, Playwright and Appium tests stay as they are and connect to an address that CrossLab
gives them.

**Status: beta (0.2.0).** Browser and Android sessions, accounts, the API and the SDKs work and are tested. No release has been published
yet, so install from a checkout. Read [what was tested](docs/status.md) and the [limits](#limits) before you rely on it.

![The dashboard's overview with nodes and sessions](docs/images/dashboard-overview.png)

## What it does

| | |
| --- | --- |
| **Browsers** | A fresh container and network for each session, removed afterwards. Screen size, language, time zone and slow networks can be set. |
| **Android** | Boots an emulator, starts Appium, installs APKs, and shows the screen live. |
| **By hand** | Use a browser or an emulator in the dashboard, with mouse and keyboard. |
| **Evidence** | Screenshots, video, console, network and device logs, Playwright traces. |
| **Test runs** | Import JUnit, NUnit, TRX and Playwright reports, filter them, and compare two runs. |
| **Teams** | Organizations, projects, roles, scoped API keys, quotas, reservations and an audit log. |
| **Several computers** | Linux and Windows nodes join with a one-time code. Traffic to them is encrypted. |
| **Connections** | REST API, SDKs for .NET, TypeScript and Python, a command line, CI examples, and an MCP server for AI agents. |

## A look at the dashboard

**Use a browser by hand.** The live view takes your mouse and keyboard, and the timeline shows each step of the session.

![A Chrome session in the live view, with its timeline and details](docs/images/dashboard-session.png)

**See what failed.** Import your test reports, filter them, and compare a run with an earlier one.

| A test run | What changed since the last run |
| --- | --- |
| ![A test run with one failed and nine passed tests](docs/images/dashboard-run.png) | ![Two runs compared: one test still fails and one is fixed](docs/images/dashboard-compare.png) |

**Set it up and keep it healthy.**

| Browsers that your nodes offer | Templates for sessions |
| --- | --- |
| ![The list of Selenium and Playwright browsers](docs/images/dashboard-browsers.png) | ![A session template with screen size, language and time zone](docs/images/dashboard-templates.png) |
| **Getting started** | **Diagnostics** |
| ![The steps from the first account to the first browser](docs/images/dashboard-getting-started.png) | ![Checks of the database, evidence storage, configuration and nodes](docs/images/dashboard-diagnostics.png) |

The pictures show version 0.2.0 with sample data.

## What runs where

| Session | Linux node | Windows node |
| --- | --- | --- |
| Chrome, Firefox and Edge with Selenium or by hand | Yes | Yes, with Docker Desktop |
| Chromium, Firefox and WebKit with Playwright | Yes | Yes, with Docker Desktop |
| Android emulator with Appium or by hand | Yes, with KVM | Yes, with the Windows Hypervisor Platform |

WebKit is Safari's engine, not Safari itself. Real phones, iOS and macOS nodes are not supported.

## Quick start

You need Docker (Docker Desktop on Windows and macOS) with 4 GB of memory for it, about 15 GB of free disk space, and the
[.NET 10 SDK](https://dotnet.microsoft.com/download) to run the installer from a checkout.

```powershell
git clone https://github.com/vemuladheeraj/crosslab; cd crosslab
```

```powershell
dotnet run --project src/Cli/CrossLab.Cli -- setup
```

It checks the computer, writes settings with random secrets, starts CrossLab, and asks for your first account. Then open
http://localhost:8080: **Getting started** leads you to your first browser. [All ways to install](docs/installation.md)

## Connect your tests

Create an API key on the dashboard and set two variables. `crosslab exec` then starts a browser for any command, whatever its language:

```powershell
crosslab exec chrome --results results.xml --evidence evidence -- mvn test
```

The command finds the browser in `CROSSLAB_WEBDRIVER_URL`. Tests can also start their own sessions.

**Selenium** ([sample](samples/selenium-csharp), also in [Python](samples/python) and [Java](samples/java))

```csharp
using var crosslab = new CrossLabClient(CrossLabClientOptions.FromEnvironment());
await using var session = await crosslab.Sessions.StartAsync(new("chrome", "Automated"));
using var driver = new RemoteWebDriver(new Uri(session.WebDriverUrl), new ChromeOptions());
```

**Playwright** ([sample](samples/playwright-typescript))

```ts
const session = await new CrossLab().sessions.start({ environmentId: "playwright-chromium", mode: "Automated" });
const browser = await chromium.connect(session.playwrightUrl!, { headers: session.playwrightHeaders });
```

**Appium** ([sample](samples/appium-python), also in [C#](samples/CrossLab.AppiumSample))

```python
with CrossLab() as crosslab, crosslab.sessions.start("android", avd_name="pixel_8") as session:
    driver = webdriver.Remote(session.web_driver_url, options=UiAutomator2Options())
```

More: [SDKs](docs/sdk.md) · [GitHub Actions, GitLab, Azure Pipelines and Jenkins](docs/ci.md) · [REST API](docs/api.md)

## Command line and AI agents

```powershell
crosslab status
```

```powershell
crosslab sessions create chrome --record-video --wait
```

```powershell
crosslab doctor
```

[The command line](docs/cli.md) installs and upgrades CrossLab, runs tests, and finds problems. AI agents use the
[MCP server](docs/mcp.md) at `/mcp`: they start sessions, read evidence and compare runs with a key that you limit. They get no shell,
no ADB and no access to the host.

## How it works

```mermaid
flowchart LR
    people[People] --> dashboard[Dashboard]
    tests["Tests, CI, SDKs"] --> api
    agents[AI agents] -->|MCP| api
    dashboard --> api["Control plane (ASP.NET Core)"]
    api --> database[(PostgreSQL)]
    api --> evidence[(Encrypted evidence)]
    api <-->|TLS| node1["Node agent (Linux)"]
    api <-->|TLS| node2["Node agent (Windows)"]
    node1 --> browsers[Browser containers]
    browsers --> proxy[Egress filter] --> web((Internet))
    node2 --> android["Android emulators and Appium"]
```

One control plane schedules sessions and passes WebDriver, Playwright and Appium traffic to the node that runs them.
[Architecture](docs/architecture.md)

## Deployment

| Profile | For |
| --- | --- |
| `local` | Trying it and development, reachable only from this computer |
| `single-node` | One server with HTTPS that also runs the browsers |
| `multi-node` | One server with HTTPS; other computers run the sessions |
| `production` | A public name with an automatic certificate |

`crosslab setup --profile <profile>` installs each. See [deployment](docs/deployment.md) for backups, monitoring and data retention, and
[upgrading](docs/upgrading.md).

## Security

Sessions run in containers without privileges, each in a network of its own. Browsers reach public addresses only, unless you allow a host.
Every endpoint checks the caller's organization, role and key scopes. Passwords, tokens and keys are stored as hashes, and evidence
encrypted.

The node agent controls Docker, which equals administrator rights on that computer. Use computers that serve only CrossLab. There has been
no external security audit. Read [the security model](SECURITY.md) before you open CrossLab to others.

## Limits

- One control plane instance. An upgrade stops running sessions for about a minute.
- A node on a separate physical computer, a public certificate, and nodes with many simultaneous Android emulators have not been tried yet.
- The programs are not code-signed, so Windows and macOS warn about them.
- Container images are built for x64 only.

[Everything that is and is not tested](docs/status.md)

## Roadmap

Planned, not available: macOS nodes with Safari and iOS simulators, physical Android devices, and several control plane instances.
[Roadmap](docs/roadmap.md)

## Help and contributing

[Documentation](docs/README.md) · [Questions and answers](docs/faq.md) · [Support](SUPPORT.md) · [Changelog](CHANGELOG.md)

Contributions are welcome: [CONTRIBUTING.md](CONTRIBUTING.md) explains the setup and the tests. Report vulnerabilities as
[SECURITY.md](SECURITY.md) describes, never in a public issue.

## License

[Apache License 2.0](LICENSE)
