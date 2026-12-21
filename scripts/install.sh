#!/bin/sh
# Installs the CrossLab command line for this user on Linux or macOS.
# Downloads one release archive, checks its SHA-256 against the release's SHA256SUMS, and unpacks it.
#
#   sh install.sh                     the latest release, into ~/.local/bin
#   CROSSLAB_VERSION=0.2.0 sh install.sh
#
# Variables:
#   CROSSLAB_VERSION       a version instead of the latest
#   CROSSLAB_INSTALL_DIR   where to put the program (default: ~/.local/bin)
#   CROSSLAB_DOWNLOAD_URL  a folder with the release's files, for a mirror (https:// or file://)
set -eu

repository=https://github.com/vemuladheeraj/crosslab
directory=${CROSSLAB_INSTALL_DIR:-$HOME/.local/bin}

fail() {
    echo "install.sh: $1" >&2
    exit 1
}

fetch() {
    curl --fail --silent --show-error --location --proto '=https,file' --proto-redir '=https' --retry 3 --output "$2" "$1" ||
        fail "could not download $1"
}

command -v curl >/dev/null || fail "curl is needed."
case "$(uname -s)-$(uname -m)" in
    Linux-x86_64) system=linux-x64 ;;
    Linux-aarch64 | Linux-arm64) system=linux-arm64 ;;
    Darwin-arm64) system=osx-arm64 ;;
    *) fail "there is no program for $(uname -s) on $(uname -m). Use the .NET tool: dotnet tool install --global CrossLab.Cli" ;;
esac

version=${CROSSLAB_VERSION:-}
if [ -z "$version" ]; then
    [ -z "${CROSSLAB_DOWNLOAD_URL:-}" ] || fail "set CROSSLAB_VERSION together with CROSSLAB_DOWNLOAD_URL."
    # The page of the latest release redirects to its tag.
    latest=$(curl --fail --silent --show-error --head --location --proto '=https' --output /dev/null --write-out '%{url_effective}' "$repository/releases/latest") ||
        fail "could not find the latest release."
    version=${latest##*/v}
fi
version=${version#v}
case "$version" in
    [0-9]*.[0-9]*.[0-9]*) ;;
    *) fail "'$version' is not a version. Is there a release at $repository/releases?" ;;
esac

base=${CROSSLAB_DOWNLOAD_URL:-$repository/releases/download/v$version}
archive=crosslab-$version-$system.tar.gz
work=$(mktemp -d)
trap 'rm -rf "$work"' EXIT
fetch "$base/SHA256SUMS" "$work/SHA256SUMS"
fetch "$base/$archive" "$work/$archive"

expected=$(awk -v file="$archive" '$2 == file { print $1 }' "$work/SHA256SUMS")
[ -n "$expected" ] || fail "SHA256SUMS does not name $archive."
if command -v sha256sum >/dev/null; then
    actual=$(sha256sum "$work/$archive" | cut -d ' ' -f 1)
else
    actual=$(shasum -a 256 "$work/$archive" | cut -d ' ' -f 1)
fi
[ "$expected" = "$actual" ] || fail "the checksum of $archive is wrong. Nothing was installed."

mkdir "$work/program"
tar -xzf "$work/$archive" -C "$work/program"
mkdir -p "$directory"
chmod 755 "$work/program/crosslab"
installed=$("$work/program/crosslab" version) || fail "the program does not run on this system. Nothing was installed."
# Moved into place in one step, so that a running program is not overwritten.
cp "$work/program/crosslab" "$directory/.crosslab.new"
mv -f "$directory/.crosslab.new" "$directory/crosslab"

echo "Installed CrossLab $installed in $directory (checksum verified)."
case ":$PATH:" in
    *":$directory:"*) ;;
    *) echo "Add it to your PATH: export PATH=\"$directory:\$PATH\"" ;;
esac
