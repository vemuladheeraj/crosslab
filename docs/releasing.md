# Versions and releases

## Version numbers

CrossLab uses [semantic versioning](https://semver.org). The server, agent, command line, dashboard and SDKs share one number, set in
`Directory.Build.props`. `RepositoryTests` fails if another file differs.

| Kind | Example | Meaning |
| --- | --- | --- |
| Development | `0.2.0+3f2a1c` | A build from the source. The part after `+` is the commit. |
| Prerelease | `0.3.0-beta.1` | For trying. May change until the release. |
| Beta | `0.x.y` | Supported for use, with breaking changes possible in a new minor version |
| Stable | `1.0.0` and later | Breaking changes only in a new major version |

[API rules](api.md#versions-and-changes) · [Database and node rules](upgrading.md)

## Make a release

1. Raise the version in `Directory.Build.props`, `web/dashboard/package.json`, `sdk/typescript/package.json` and `sdk/python/pyproject.toml`, and the
   version that `docs/examples` and the samples name. Run `npm install` in the two npm folders.
2. In `CHANGELOG.md`, turn *Unreleased* into the version, with upgrade notes and known limits.
3. Merge, then rehearse: start the **Release** workflow by hand. It tests and builds everything and publishes nothing.
4. Push the tag `v<version>`. The workflow refuses a tag that differs from the version.
5. Check the draft release on GitHub: notes, files, `SHA256SUMS`. Publish it.

`scripts/release.ps1` builds the same files on your computer.

## What a release contains

- `crosslab` for Windows x64, Linux x64 and arm64, and macOS arm64
- the node agent for Windows x64 and Linux x64 and arm64
- the NuGet, npm and Python packages
- `install.sh`, `install.ps1` and `SHA256SUMS`
- container images on GitHub's registry: `crosslab-api`, `crosslab-dashboard`, `crosslab-node-agent` and `crosslab-egress-proxy`, for x64

`SHA256SUMS` finds damaged and swapped downloads. It is not a signature: whoever can change the release can change it as well. The programs are not
code-signed.

## Turn publishing on

Without these settings the workflow only builds. Put the secrets into an environment named `release` that needs a person's approval.

| Target | Variable | Secret |
| --- | --- | --- |
| Images on ghcr.io | `PUBLISH_IMAGES=true` | none |
| NuGet | `PUBLISH_NUGET=true` | `NUGET_API_KEY` |
| npm | `PUBLISH_NPM=true` | `NPM_TOKEN` |
| PyPI | `PUBLISH_PYPI=true` | `PYPI_TOKEN` |
