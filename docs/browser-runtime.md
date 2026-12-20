# Browser runtime setup

Each session runs in its own [Selenium standalone](https://github.com/SeleniumHQ/docker-selenium) container on its own Docker network.

## Catalogue

Defined under `Sessions:Environments` in the API's `appsettings.json`:

| Id | Browser | Image tag | Default resources |
|---|---|---|---|
| `chrome` | Chrome 159 | `159.0.8154.58-chromedriver-159.0.8154.59-grid-4.55.0-20261212` | 2 CPU, 2 GB |
| `firefox` | Firefox 161 | `161.0.1-geckodriver-0.37.1-grid-4.55.0-20261212` | 2 CPU, 2 GB |

Tags are pinned; `latest` is rejected at startup. To change a version, edit the image and `Version` together and run the browser tests. Edge is not offered: its image has not been tested here and Microsoft's licence terms need checking first.

Images are large (Chrome is about 3.4 GB unpacked). Pull them before the first session so it does not wait:

```powershell
docker pull selenium/standalone-chrome:159.0.8154.58-chromedriver-159.0.8154.59-grid-4.55.0-20261212
docker pull selenium/standalone-firefox:161.0.1-geckodriver-0.37.1-grid-4.55.0-20261212
```

## Node settings (`Agent:Runtime`)

| Setting | Default | Meaning |
|---|---|---|
| `Enabled` | `true` | Offer browser sessions |
| `Browsers` | `chrome`, `firefox` | Advertised as `browser:<name>` when Docker runs Linux containers |
| `AllowedImagePrefixes` | `selenium/standalone-` | Nothing else is ever run |
| `Connectivity` | `PublishedPort` | `Network` when the agent is itself a container |
| `EgressProxyContainer` | none (Compose: `crosslab-egress-proxy`) | Filter session traffic through this container. Needs `Network` connectivity and Docker Engine 28+ |
| `ControlPlaneLeaseSeconds` | `60` | Remove all session containers after this long without the control plane |
| `ReadinessTimeoutSeconds` | `120` | Time for the browser server to come up |
| `ShmSizeMb`, `PidsLimit` | `1024`, `2048` | Container limits |

`Agent:Gateway:ListenUrl` (default `http://127.0.0.1:5090`) is where the control plane reaches the node; set `AdvertisedUrl` when the address differs from the listen address.

## Network access from session browsers

In the Compose stack a browser reaches public sites only, through the `egress-proxy` service. To test an app on your machine or LAN, list its host in `.env`:

```ini
CROSSLAB_EGRESS_ALLOW=host.docker.internal 192.168.1.20
```

Then recreate the proxy while no sessions are running:

```powershell
docker compose up -d egress-proxy
```

Use `http://host.docker.internal:<port>` in the browser for an app on the Docker host; `localhost` there means the browser's own container. The app must accept that host name. Refused pages show `ERR_ACCESS_DENIED`.

## Cleanup guarantees

1. Stop, failure and expiry: the node collects the container log and removes the container and network.
2. Containers the control plane does not list are removed on the next sync.
3. Control plane unreachable for the lease period: the node removes everything.
4. Agent not running: each container ends itself at the session's expiry time. The exited container is removed when the agent returns.
