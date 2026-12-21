# Install CrossLab

`crosslab setup` installs CrossLab with Docker Compose. It checks the computer first, never deletes data, and can be run again at any time to
repair an installation.

## Requirements

| | |
| --- | --- |
| System | Windows 10 or 11, or Linux, on x64. macOS on Apple silicon runs the command and the control plane's images only by emulation, which is not tested. |
| Docker | Engine 28 or newer with Linux containers and Compose 2.24 or newer |
| Memory | 4 GB for Docker, plus 2 GB for each browser that runs at the same time |
| Disk | 15 GB. Each browser image takes 1 to 3 GB. |
| Android | Hardware virtualization and the Android SDK on the node ([details](android-emulator.md)) |

## Get the command

### From a checkout

Works today. Needs the .NET 10 SDK.

```powershell
git clone https://github.com/vemuladheeraj/crosslab; cd crosslab
```

```powershell
dotnet pack src/Cli/CrossLab.Cli -c Release -o artifacts/cli
```

```powershell
dotnet tool install --global --add-source artifacts/cli CrossLab.Cli
```

In a checkout, `crosslab setup` builds the images from the source.

### From a release

> No release is published yet. These steps apply from the first one on.

A release contains one program per system. The installers download it, compare its SHA-256 with the release's `SHA256SUMS`, and put it into
your user account. They need no administrator rights. Read the script before you run it:

```powershell
Invoke-WebRequest https://github.com/vemuladheeraj/crosslab/releases/latest/download/install.ps1 -OutFile install.ps1
```

```powershell
notepad install.ps1
```

```powershell
powershell -ExecutionPolicy Bypass -File install.ps1
```

On Linux and macOS:

```sh
curl -fsSLO https://github.com/vemuladheeraj/crosslab/releases/latest/download/install.sh
less install.sh
sh install.sh
```

Without a script: download the archive for your system and `SHA256SUMS`, check them with `sha256sum --check --ignore-missing SHA256SUMS`, and
unpack `crosslab`.

Outside a checkout, `crosslab setup` writes the Compose files that it contains into the current folder and uses the release's images.

## Run the setup

```powershell
crosslab setup
```

It asks for the first account and a password. Then open the address that it prints.

| Profile | Command | Result |
| --- | --- | --- |
| Local | `crosslab setup` | http://localhost:8080, only from this computer |
| Single node | `crosslab setup --profile single-node --domain lab.internal` | HTTPS with a private authority, and browsers on the same computer |
| Multi node | `crosslab setup --profile multi-node --domain lab.internal` | HTTPS, and no browsers here. [Add nodes](linux-node.md) afterwards. |
| Production | `crosslab setup --profile production --domain lab.example.com` | HTTPS with a public certificate. Ports 80 and 443 must be reachable from the internet. |

Useful options:

- `--dry-run` checks the computer and shows what would happen.
- `--port`, `--https-port` and `--http-port` choose other ports. Setup reports a port that is taken.
- `--stack` names the Compose project, to keep several installations apart.
- `--internal-tls` uses a private authority with the production profile too.

Without a terminal, for scripts:

```sh
crosslab setup --profile single-node --domain lab.internal --email admin@example.com --name Admin --organization Example --password-stdin < password.txt
```

## What it writes

| File | Content |
| --- | --- |
| `.env` | Settings. With the local profile, also the random secrets. |
| `deploy/secrets/` | Random secrets of the other profiles, one per file |
| `deploy/ca.crt` | The private authority's certificate, which other computers must trust |

**Copy `deploy/secrets/` to a safe place.** Without its `artifact_key`, saved evidence cannot be read. Keep it apart from backups.

## Trust a private authority

Browsers warn until the computer trusts `deploy/ca.crt`. The command does it with `crosslab login --ca-certificate ca.crt`. For tests:

| Program | How |
| --- | --- |
| Node.js, Playwright | `NODE_EXTRA_CA_CERTS=ca.crt` |
| Python | `SSL_CERT_FILE=ca.crt` and `REQUESTS_CA_BUNDLE=ca.crt` |
| Java | `keytool -importcert -cacerts -file ca.crt -alias crosslab` |
| .NET | The system's trusted roots |

## Check it

```powershell
crosslab doctor
```

It names each problem and what to do. The dashboard's **Diagnostics** page shows the server's part of it.

## Remove it

`docker compose down` in the installation's folder stops CrossLab and keeps the data. With `-v` it also deletes the database and all evidence, for good.
