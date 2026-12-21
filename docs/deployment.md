# Self-hosted deployment and operations

## Production Compose

```powershell
crosslab setup --profile production --domain crosslab.example.com
```

It does all of the following ([installation](installation.md)). To do it by hand instead:

```powershell
.\scripts\new-production-secrets.ps1
# .env: CROSSLAB_DOMAIN=crosslab.example.com  CROSSLAB_ALLOWED_HOSTS=crosslab.example.com;api
docker compose -f docker-compose.yml -f deploy/compose.production.yml up -d --build
```

`deploy/compose.production.yml` layers these changes over the development stack:

| | Development (`docker-compose.yml`) | Production overlay |
|---|---|---|
| Entry point | dashboard on `127.0.0.1:8080`, API on `127.0.0.1:5080` | Caddy on 80/443 with automatic HTTPS; nothing else published |
| Secrets | `.env` values | files in `deploy/secrets/`, mounted as Docker secrets and read as settings (key per file) |
| Cookies | Secure when the request is HTTPS | always Secure |
| Client addresses | taken from the connection | taken from `X-Forwarded-For`, trusted only from the internal network `172.30.250.0/24` |
| Logs | text | JSON lines on stdout (`docker compose logs`, or any log shipper) |
| Restart | node agent only | every service |

Set `CROSSLAB_SUBNET` in `.env` if it collides with your networks. `CROSSLAB_HTTP_PORT` and `CROSSLAB_HTTPS_PORT` change the ports, and
`CROSSLAB_TLS="tls internal"` uses a private authority instead of a public certificate. To use your own
reverse proxy instead of Caddy, forward everything to the dashboard container, keep WebSocket upgrades,
set a read timeout of at least an hour, and add the proxy's network to `Proxy__TrustedNetworks__0`.

**First account.** The API logs that no account exists; open the dashboard and create it with the setup
token from `deploy/secrets/setup_token`. Further people need an invitation (registration is
`InviteOnly`; `Auth__Registration` can be `Open` or `Closed`).

**Nodes.** The overlay's node agent pairs with the registration token. Other hosts can pair with a
one-time code from the Nodes page instead (see [linux-node.md](linux-node.md)).

## Clean installation by hand, step by step

Tested from an empty copy of the repository on Docker Desktop. You need Docker with Compose, a DNS name that
points at the host, and ports 80 and 443 open.

1. **Secrets:** `.\scripts\new-production-secrets.ps1`. Copy `deploy/secrets/` to a safe place.
2. **Settings:** `Copy-Item .env.example .env`, then set `CROSSLAB_DOMAIN` and `CROSSLAB_ALLOWED_HOSTS` (above).
3. **Start:** the `docker compose ... up -d --build` command above. The API creates the database schema itself.
   `https://<domain>/health/ready` answers `200` when it is done.
4. **First account:** open `https://<domain>` and use the token in `deploy/secrets/setup_token`.
5. **Node:** the one in the stack is already on the **Nodes** page. Add others with **Pair a node**
   ([Linux](linux-node.md)).
6. **Browser session:** **New session**, Chrome, Manual. The first start downloads the browser image.
7. **Android session:** needs a node with the Android SDK and hardware virtualization
   ([emulator](android-emulator.md), [Appium](android-appium.md)); then **Android devices**, **New Android session**.
8. **Automation:** create a key on **API keys** and use it with [Selenium](selenium-csharp.md),
   [Playwright](playwright.md), the [CLI](cli.md) or [GitHub Actions](examples/github-actions.yml).
9. **Evidence:** on the session's page under **Files**, or `crosslab artifacts download <session>`.
10. **Backup, and try the restore once:** see [below](#backup-and-restore).

## Traffic between the control plane and nodes

The API opens connections to each node's gateway for WebDriver, Playwright, Appium, live views and evidence.
With `Agent__Gateway__ListenUrl` and `AdvertisedUrl` set to `https://`, that traffic is encrypted and both
sides prove who they are:

- **The node** makes its own certificate and key (P-256, one year, renewed 30 days before the end). The key
  stays in the agent's state folder, readable only by its account (DPAPI on Windows, mode 0600 on Linux).
  The agent reports the certificate's SHA-256 fingerprint when it pairs and with every heartbeat, which it
  signs in to with its node secret. The API accepts that certificate and no other. No certificate authority
  is involved, so there is no signing key to guard.
- **The API** sends the runtime key of the session with each request, inside the encrypted connection. The
  key is random, belongs to one session and one node, and stops working when the session ends.

What this rests on: the heartbeat must reach the API unaltered, so a node on another host must use the
public `https://` address as `Agent__ControlPlaneUrl`. The agent warns when it is given plain `http://`.

| Task | How |
|---|---|
| Replace a certificate and secret | **Nodes > Rotate secret**. The agent makes a new certificate, reports both, and switches after the API has accepted the report. Nothing is interrupted. |
| A node was compromised | **Revoke** it. Its secret and fingerprint stop counting at once and running sessions on it end. Pair again with a new code. |
| Use your own certificate | Put a TLS proxy in front of the node's gateway, keep `ListenUrl` on loopback `http://`, and set `AdvertisedUrl` to the proxy's `https://` address. The API then checks the certificate in the ordinary way. |

`Nodes__RequireTls` (on in the production overlay) gives no sessions to a node whose gateway is plain HTTP.
The node stays visible, and the Nodes page and `crosslab nodes diagnose` say why. Without that setting the
node page and `crosslab nodes show` tell you when traffic is not encrypted.

## Evidence encryption

Set `Artifacts__EncryptionKey` to encrypt evidence files; the production overlay does, with
`deploy/secrets/artifact_key`. The value is `id:key`: any short name, and 32 random bytes in base64.

Each file gets its own random AES-256 key, which is stored in the file encrypted with your key. The content
is sealed in 64 KB pieces with AES-GCM, so files are never held in memory whole, and a file that was
changed, cut short or swapped with another one is refused.

**It protects** evidence on a stolen disk, a copied volume or a leaked backup. **It does not protect**
against someone who controls the running API host, because the API must hold the key. The database (names,
URLs, sizes, hashes) is not encrypted: use disk encryption for that.

- **Existing files** stay readable and are encrypted in the background when the API next starts.
- **New key:** move the old value to `Artifacts__PreviousEncryptionKeys` (comma-separated, also possible as
  a secret file), set a new key with a new id, and restart. Every file is moved to the new key; the log says
  how many. Then remove the old one, but keep it as long as you keep backups from that time.
- **`Artifacts__RequireEncryption=true`** also refuses files that are not encrypted. Turn it on once the log
  says that old files were converted.
- **Losing the key loses the evidence.** There is no recovery. Keep a copy in a password manager or vault,
  not next to the backups.

## Security settings

| Setting | Default | Notes |
|---|---|---|
| `AllowedHosts` | `localhost;127.0.0.1;[::1];api` | Names the API answers to. Blocks DNS rebinding. |
| `RateLimits__RequestsPerMinute` | 1200 | Per credential (or address without one). |
| `RateLimits__CredentialsPerMinute` | 20 | Per address, for sign-in, registration, password reset, pairing and metrics. |
| `Auth__AccessTokenMinutes` / `RefreshTokenDays` / `MaxSessionDays` | 15 / 14 / 30 | Sign-in lifetimes. |
| `Auth__MinPasswordLength` | 12 | After 5 failed sign-ins in a row an account locks for 1 minute, doubling with each further failure up to 15 minutes. |
| `Proxy__TrustedNetworks__N` | none | Only these may set forwarded headers. |
| `Metrics__Token` | none | Enables `/metrics`. |
| `Nodes__RequireTls` | off, on in the overlay | No sessions for nodes without TLS. |
| `Artifacts__EncryptionKey` | none, set in the overlay | Encrypts evidence files. |

**CORS** is not enabled: the dashboard and API share one origin, and browsers refuse cross-origin reads.
**CSRF**: cookie sign-ins must send the `X-CrossLab-Csrf` header on every request that changes something, and cookies are
`SameSite=Strict`; API keys are bearer tokens and are not sent by browsers on their own.

## Monitoring

- `GET /health/live`: the process is up. `GET /health/ready`: the database answers. Both are public and
  reveal nothing else.
- `GET /metrics` (Prometheus text, bearer `Metrics__Token`): sessions by phase, queue depth, finished and
  failed sessions and failure ratio (24 h), median start-up time, nodes online, Android images available,
  and per node: up, heartbeat age, sessions, CPU and memory use, reserved CPU, free disk. No organization,
  person or test names.
- Dashboard **Overview** shows the same for one organization. **Nodes** shows each node's health and a
  diagnosis; `crosslab nodes diagnose` prints the same.
- Audit log: **Audit log** page or `GET /api/v1/audit` (Admin and Owner).

Example Prometheus job:

```yaml
- job_name: crosslab
  scheme: https
  authorization: { credentials_file: /etc/prometheus/crosslab_metrics_token }
  static_configs: [{ targets: ["crosslab.example.com"] }]
```

The production overlay does not route `/metrics` through Caddy (it proxies the dashboard, which does not
forward it). Scrape the API container on the internal network, or add a `handle /metrics` block.

## Data lifecycle

| Data | Kept for | Setting |
|---|---|---|
| Evidence files | per organization, default 7 days | Organization settings, `Artifacts__RetentionDays` default |
| Finished sessions, their events, empty test runs | 90 days, or until their evidence is deleted if that is later | `Retention__SessionDays` |
| Audit events | 365 days | `Retention__AuditDays` (minimum 30) |
| Expired sign-ins, reset links, invitations | removed a day after expiry | — |

The retention job runs hourly and works per organization. Deleting an organization is not offered;
removing members and revoking keys and nodes stops all access to it.

## Backup and restore

`crosslab backup`, `crosslab restore <backup>` and `crosslab upgrade` do this for an installation made by `crosslab setup`
([upgrading](upgrading.md)). The scripts do it for any other:

```powershell
.\scripts\backup.ps1 -ComposeFiles docker-compose.yml,deploy/compose.production.yml -Output D:\backups
.\scripts\restore.ps1 -Backup D:\backups\crosslab-20261221-020000 -ComposeFiles docker-compose.yml,deploy/compose.production.yml -Force
```

A backup is a `pg_dump` custom-format file, a copy of the evidence files, and a manifest with the dump's
SHA-256. Restore checks the hash, stops the API and node agent, restores the database in one transaction,
puts the evidence back and starts everything.

Evidence is encrypted in the backup too. Keep `deploy/secrets/` somewhere else than the backups: with
`artifact_key` beside them, encryption protects nothing. Restoring needs that key.

**Upgrading an installation from before evidence encryption:** run `scripts/new-production-secrets.ps1`
again. It keeps every existing file and adds the missing `artifact_key`.

**Migrations** run when the API starts (`Database__MigrateOnStartup`). They are forward only and are tested
against a database with the previous release's schema (`UpgradeTests`). Take a backup before upgrading:
there is no automatic downgrade. A backup from an older version can be restored into a newer one; the
API migrates it on start.
