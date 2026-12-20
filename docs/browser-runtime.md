# Browser runtime setup

Each session runs in its own hardened container on its own Docker network — either a [Selenium standalone](https://github.com/SeleniumHQ/docker-selenium) container (Chrome, Firefox, Edge) or a [Playwright](https://playwright.dev/) remote server container (Chromium, Firefox). Optional MP4 video recording uses a companion `selenium/video` sidecar container on the same isolated network.

## Catalogue

Defined under `Sessions:Environments` in the API's `appsettings.json`:

| Id | Engine | Browser | Image tag | Default resources |
|---|---|---|---|---|
| `chrome` | Selenium | Chrome 159 | `selenium/standalone-chrome:159.0.8154.58-chromedriver-159.0.8154.59-grid-4.55.0-20261212` | 2 CPU, 2 GB |
| `firefox` | Selenium | Firefox 161 | `selenium/standalone-firefox:161.0.1-geckodriver-0.37.1-grid-4.55.0-20261212` | 2 CPU, 2 GB |
| `edge` | Selenium | Edge 159 | `selenium/standalone-edge:4.55.0-20261212` | 2 CPU, 2 GB |
| `playwright-chromium` | Playwright | Chromium 1.66.0 | `mcr.microsoft.com/playwright:v1.66.0-noble` | 2 CPU, 2 GB |
| `playwright-firefox` | Playwright | Firefox 1.66.0 | `mcr.microsoft.com/playwright:v1.66.0-noble` | 2 CPU, 2 GB |

Tags are pinned; `latest` is rejected at startup. To change a version, edit the image and `Version` together and run the browser tests. Note: check Microsoft's licence terms before redistributing or hosting Edge in production environments.

Images are large (a few gigabytes each). Pull them before the first session so it does not wait:

```powershell
docker pull selenium/standalone-chrome:159.0.8154.58-chromedriver-159.0.8154.59-grid-4.55.0-20261212
docker pull selenium/standalone-firefox:161.0.1-geckodriver-0.37.1-grid-4.55.0-20261212
docker pull selenium/standalone-edge:4.55.0-20261212
docker pull mcr.microsoft.com/playwright:v1.66.0-noble
docker pull selenium/video:ffmpeg-9.0.3-20261212
```

## Node settings (`Agent:Runtime`)

| Setting | Default | Meaning |
|---|---|---|
| `Enabled` | `true` | Offer browser sessions |
| `Browsers` | `chrome`, `firefox`, `edge` | Advertised as `browser:<name>` when Docker runs Linux containers |
| `PlaywrightBrowsers` | `chromium`, `firefox` | Advertised as `playwright:<name>` when Docker runs Linux containers |
| `AllowedImagePrefixes` | `selenium/standalone-`, `selenium/video:`, `mcr.microsoft.com/playwright:` | Nothing else is ever run |
| `VideoImage` | `selenium/video:ffmpeg-9.0.3-20261212` | Optional pinned ffmpeg sidecar image; advertises `video` capability |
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
