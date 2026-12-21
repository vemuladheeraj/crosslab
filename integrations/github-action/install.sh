#!/usr/bin/env bash
# Installs the crosslab command on a runner with the verifying installer of the same release.
set -euo pipefail

root=$(cd "$GITHUB_ACTION_PATH/../.." && pwd)
if [ -z "${CROSSLAB_VERSION:-}" ]; then
    CROSSLAB_VERSION=$(sed -n 's:.*<Version>\(.*\)</Version>.*:\1:p' "$root/Directory.Build.props")
fi
export CROSSLAB_VERSION CROSSLAB_INSTALL_DIR="$RUNNER_TEMP/crosslab-bin"
mkdir -p "$CROSSLAB_INSTALL_DIR"
if [ "$RUNNER_OS" = Windows ]; then
    powershell -NoProfile -ExecutionPolicy Bypass -File "$(cygpath -w "$root/scripts/install.ps1")" -KeepPath
    cygpath -w "$CROSSLAB_INSTALL_DIR" >> "$GITHUB_PATH"
else
    sh "$root/scripts/install.sh"
    echo "$CROSSLAB_INSTALL_DIR" >> "$GITHUB_PATH"
fi
