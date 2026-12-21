# Troubleshooting

Start with this. It names most problems and their solution:

```powershell
crosslab doctor
```

The dashboard's **Diagnostics** page shows the same for the server and its nodes. To ask for [help](../SUPPORT.md), `crosslab support-bundle` collects
versions, node states and recent failures without secrets. Read the file before you share it.

| Message | Cause and fix |
|---|---|
| `crosslab setup`: *Port … is in use* | Another program has it. Choose another with `--port`, `--http-port` or `--https-port`. |
| `crosslab setup`: *Docker is not running* or *not installed* | Start Docker Desktop, or install Docker Engine 28 or newer with Compose. |
| `SSL` or *certificate* errors from a command or test | The server uses a private authority. [Trust it](installation.md#trust-a-private-authority). |
| Exit code 3 from `crosslab` | The key or sign-in expired or was revoked. Sign in again, or create a key. |
| Exit code 7, or *quota* | The organization's or project's limit is reached. Stop sessions, or ask an administrator to raise it. |
| Playwright: `401` when it connects | Send the token as a header: `connect(url, { headers: session.playwrightHeaders })`. |
| Playwright: *version mismatch* | Use the Playwright version of the environment, which `crosslab envs` shows. |
| Test report: *not recognized* | It is not JUnit XML, NUnit 3 XML, TRX or Playwright JSON. Name the `--format` if the file has several root elements. |


## Sessions and the Compose stack

| Symptom | Cause and fix |
|---|---|
| `bind: ... forbidden by its access permissions` on 5432 | A local PostgreSQL or a Windows reserved range owns the port. Set `POSTGRES_PORT=55432` in `.env`. |
| `dockerDesktopLinuxEngine ... cannot find the file` | Docker Desktop is not running. |
| Environments show *Unavailable* | No online node has Docker with Linux containers. `docker compose logs node-agent`. |
| Session ends `AllocationFailed` | No node had free CPU or memory within 2 minutes. Stop sessions or lower the session's resources. A 2-CPU node holds only one session at the default 2 CPUs. |
| Session ends `StartupFailed` | See the session's events and `container.log`. A first image pull can be slow: pull it beforehand. |
| `ExecutionFailed: the execution node stopped responding` | The agent stopped or lost the API for over a minute. |
| API answers `400` to everything | The host name you used is not in `AllowedHosts` / `CROSSLAB_ALLOWED_HOSTS`. |
| `An Application Control policy has blocked this file` | Windows Smart App Control blocks some freshly built, unsigned .NET files. Run through Docker (`docker compose up`, `docker compose --profile e2e run --rm --build e2e`), which needs no local binaries. |
| A page shows `ERR_ACCESS_DENIED` or cannot be reached | The address is private and filtered. Add the host to `CROSSLAB_EGRESS_ALLOW` ([details](browser-runtime.md)). |
| Every page fails after `egress-proxy` was recreated | Running sessions lost their proxy. Stop them and start new ones. |
| Viewer shows *disconnected* | The session ended, or the API restarted. Use **Reconnect**. |
| `dotnet run` API cannot authenticate to PostgreSQL | It defaults to port 5432. Set `ConnectionStrings__CrossLab` with your `POSTGRES_PORT`. |
