# Troubleshooting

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
