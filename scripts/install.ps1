<#
.SYNOPSIS
Installs the CrossLab command line for this user on Windows.

.DESCRIPTION
Downloads one release archive, checks its SHA-256 against the release's SHA256SUMS, unpacks it, and adds its folder to
your PATH. Needs no administrator rights. The program is not code-signed yet.

.EXAMPLE
./install.ps1 -Version 0.2.0
#>
[CmdletBinding()]
param(
    # Without it, the latest release.
    [string] $Version = $env:CROSSLAB_VERSION,
    [string] $Directory = $(if ($env:CROSSLAB_INSTALL_DIR) { $env:CROSSLAB_INSTALL_DIR } else { Join-Path $env:LOCALAPPDATA 'Programs\CrossLab' }),
    # A folder with the release's files, for a mirror: https:// or a local path.
    [string] $DownloadUrl = $env:CROSSLAB_DOWNLOAD_URL,
    [switch] $KeepPath
)

$ErrorActionPreference = 'Stop'
$ProgressPreference = 'SilentlyContinue'
[Net.ServicePointManager]::SecurityProtocol = [Net.SecurityProtocolType]::Tls12
$repository = 'https://github.com/vemuladheeraj/crosslab'

if (-not $Version) {
    if ($DownloadUrl) { throw 'Give -Version together with -DownloadUrl.' }
    $release = Invoke-RestMethod 'https://api.github.com/repos/vemuladheeraj/crosslab/releases/latest' -Headers @{ 'User-Agent' = 'crosslab-installer' }
    $Version = $release.tag_name
}

$Version = $Version.TrimStart('v')
if ($Version -notmatch '^\d+\.\d+\.\d+([-+][0-9A-Za-z.-]+)?$') { throw "'$Version' is not a version." }
if (-not $DownloadUrl) { $DownloadUrl = "$repository/releases/download/v$Version" }
$isWeb = $DownloadUrl -like 'https://*'
if (-not $isWeb -and -not (Test-Path $DownloadUrl -PathType Container)) { throw 'The download address must start with https:// or be a folder.' }

$archive = "crosslab-$Version-win-x64.zip"
$work = Join-Path ([IO.Path]::GetTempPath()) "crosslab-install-$([Guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory $work | Out-Null
try {
    foreach ($file in 'SHA256SUMS', $archive) {
        $target = Join-Path $work $file
        if ($isWeb) { Invoke-WebRequest "$($DownloadUrl.TrimEnd('/'))/$file" -OutFile $target -UseBasicParsing }
        else { Copy-Item (Join-Path $DownloadUrl $file) $target }
    }

    $line = Get-Content (Join-Path $work 'SHA256SUMS') | Where-Object { ($_ -split '\s+', 2)[1] -eq $archive }
    if (-not $line) { throw "SHA256SUMS does not name $archive." }
    $actual = (Get-FileHash (Join-Path $work $archive) -Algorithm SHA256).Hash
    if ($actual -ne ($line -split '\s+', 2)[0]) { throw "The checksum of $archive is wrong. Nothing was installed." }

    Expand-Archive (Join-Path $work $archive) (Join-Path $work 'program')
    $installed = & (Join-Path $work 'program\crosslab.exe') version
    if ($LASTEXITCODE -ne 0) { throw 'The program does not run on this system. Nothing was installed.' }
    New-Item -ItemType Directory -Force $Directory | Out-Null
    Copy-Item (Join-Path $work 'program\crosslab.exe') $Directory -Force
}
finally {
    Remove-Item $work -Recurse -Force
}

Write-Host "Installed CrossLab $installed in $Directory (checksum verified)."
$userPath = [Environment]::GetEnvironmentVariable('Path', 'User')
if (-not $KeepPath -and ($userPath -split ';') -notcontains $Directory) {
    [Environment]::SetEnvironmentVariable('Path', (($userPath, $Directory | Where-Object { $_ }) -join ';').TrimStart(';'), 'User')
    $env:Path += ";$Directory"
    Write-Host 'Added it to your PATH. Open a new terminal to use it there.'
}
