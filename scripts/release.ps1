<#
.SYNOPSIS
Builds everything a release consists of, except the container images. Publishes nothing.

.DESCRIPTION
Writes to -Output: the command line for four systems, the node agent for Windows and Linux, the NuGet, npm and Python
packages, the installers, and SHA256SUMS over all of them. The release workflow runs the same script.
Needs the .NET 10 SDK, Node.js and Python with the "build" package. Runs in Windows PowerShell 5.1 and PowerShell 7.
Build release archives on Linux: archives that Windows makes do not mark the Linux and macOS programs as executable.

.EXAMPLE
./scripts/release.ps1 -Output artifacts/release
#>
[CmdletBinding()]
param(
    [string] $Output = 'artifacts/release',
    # Must be the version in Directory.Build.props. The workflow passes the tag's version.
    [string] $Version,
    [string] $Python = 'python',
    [string[]] $CliSystems = @('win-x64', 'linux-x64', 'linux-arm64', 'osx-arm64'),
    [string[]] $AgentSystems = @('win-x64', 'linux-x64', 'linux-arm64'),
    [switch] $SkipPackages
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
# Git Bash puts its own tar first on the PATH, and that one takes C: for a computer's name.
$tar = if ($env:SystemRoot) { Join-Path $env:SystemRoot 'System32\tar.exe' } else { 'tar' }
$props = [xml](Get-Content (Join-Path $root 'Directory.Build.props') -Raw)
$actual = ($props.Project.PropertyGroup | Where-Object { $_.Version } | Select-Object -First 1).Version
if ($Version -and $Version -ne $actual) {
    throw "The tag says $Version, but Directory.Build.props says $actual."
}

function Invoke-Tool([string] $Program, [string[]] $Arguments) {
    # Windows PowerShell takes a program's messages on standard error for failures. The exit code decides.
    $ErrorActionPreference = 'Continue'
    & $Program @Arguments | Out-Host
    if ($LASTEXITCODE -ne 0) { throw "$Program $($Arguments -join ' ') failed with exit code $LASTEXITCODE." }
}

if (-not [IO.Path]::IsPathRooted($Output)) { $Output = Join-Path $root $Output }
if ((Test-Path $Output) -and (Get-ChildItem $Output)) {
    throw "$Output is not empty. Choose another folder, so that no old file gets into the release."
}

New-Item -ItemType Directory -Force $Output | Out-Null
$work = Join-Path ([IO.Path]::GetTempPath()) "crosslab-release-$([Guid]::NewGuid().ToString('N'))"
New-Item -ItemType Directory $work | Out-Null
Push-Location $root
try {
    function Publish-Program([string] $Project, [string] $Name, [string] $System) {
        $folder = Join-Path $work "$Name-$System"
        Invoke-Tool dotnet @('publish', $Project, '-c', 'Release', '-r', $System, '--self-contained', '-o', $folder, '--nologo', '-v', 'quiet',
            '-p:PublishSingleFile=true', '-p:DebugType=none', '-p:GenerateDocumentationFile=false')
        Copy-Item LICENSE $folder
        Get-ChildItem $folder -Filter 'appsettings.Development.json' | Remove-Item
        $archive = Join-Path $Output "$Name-$actual-$System"
        if ($System -like 'win-*') {
            Compress-Archive (Join-Path $folder '*') "$archive.zip"
        }
        else {
            Invoke-Tool $tar @('-czf', "$archive.tar.gz", '-C', $folder, '.')
        }
    }

    foreach ($system in $CliSystems) { Publish-Program 'src/Cli/CrossLab.Cli' 'crosslab' $system }
    foreach ($system in $AgentSystems) { Publish-Program 'src/NodeAgent/CrossLab.NodeAgent' 'crosslab-node-agent' $system }

    if (-not $SkipPackages) {
        foreach ($project in 'src/ControlPlane/CrossLab.Contracts', 'sdk/dotnet/CrossLab.Client', 'src/Cli/CrossLab.Cli') {
            Invoke-Tool dotnet @('pack', $project, '-c', 'Release', '-o', $Output, '--nologo', '-v', 'quiet')
        }

        Invoke-Tool npm @('--prefix', 'sdk/typescript', 'ci', '--no-audit', '--no-fund')
        Push-Location sdk/typescript
        try { Invoke-Tool npm @('pack', '--pack-destination', $Output) } finally { Pop-Location }
        Invoke-Tool $Python @('-m', 'build', 'sdk/python', '--outdir', $Output)
    }

    Copy-Item scripts/install.sh, scripts/install.ps1 $Output
    $lines = Get-ChildItem $Output -File | Sort-Object Name | ForEach-Object {
        "$((Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant())  $($_.Name)"
    }
    [IO.File]::WriteAllText((Join-Path $Output 'SHA256SUMS'), ($lines -join "`n") + "`n")
    Write-Host "Version $actual, $($lines.Count) files in $Output"
}
finally {
    Pop-Location
    Remove-Item $work -Recurse -Force
}
