<#
.SYNOPSIS
  Backs up a CrossLab Compose installation: the database (pg_dump custom format) and the evidence files.

.DESCRIPTION
  Safe to run while CrossLab is in use: pg_dump takes a consistent snapshot. Evidence written during the
  copy may be missing from the backup. Keep backups somewhere other than this host.

  Encrypted evidence stays encrypted in the backup, so a backup alone does not reveal it. The key
  (deploy/secrets/artifact_key or CROSSLAB_ARTIFACT_KEY) is not included: keep it somewhere else, and do not
  lose it, because nothing can read the evidence without it.

.EXAMPLE
  .\scripts\backup.ps1
  .\scripts\backup.ps1 -ComposeFiles docker-compose.yml,deploy/compose.production.yml -Output D:\backups
#>
[CmdletBinding()]
param(
    [string]$Project = 'crosslab',
    [string[]]$ComposeFiles = @('docker-compose.yml'),
    [string]$EnvFile,
    [string]$Output = (Join-Path (Get-Location).Path 'backups'),
    [switch]$SkipArtifacts
)

$ErrorActionPreference = 'Stop'

# Works in Windows PowerShell 5.1 and PowerShell 7: stop on a failed docker command.
function Invoke-Docker {
    # Docker writes progress to stderr. Windows PowerShell 5.1 turns redirected stderr into errors, so only
    # the exit code decides whether the command failed.
    $ErrorActionPreference = 'Continue'
    & docker @args 2>&1 | ForEach-Object { "$_" }
    if ($LASTEXITCODE -ne 0) { throw "docker $($args -join ' ') failed with exit code $LASTEXITCODE" }
}
$compose = @('compose', '-p', $Project) + ($ComposeFiles | ForEach-Object { '-f', $_ })
if ($EnvFile) { $compose += @('--env-file', $EnvFile) }
$stamp = (Get-Date).ToUniversalTime().ToString('yyyyMMdd-HHmmss')
$target = Join-Path $Output "crosslab-$stamp"
New-Item -ItemType Directory -Force -Path $target | Out-Null

Write-Host "Dumping the database..."
Invoke-Docker @compose exec -T postgres pg_dump -U crosslab -d crosslab --format=custom --file=/tmp/crosslab.dump
Invoke-Docker @compose cp postgres:/tmp/crosslab.dump (Join-Path $target 'crosslab.dump')
Invoke-Docker @compose exec -T postgres rm -f /tmp/crosslab.dump

if (-not $SkipArtifacts) {
    Write-Host "Copying evidence files..."
    Invoke-Docker @compose cp api:/var/lib/crosslab-artifacts (Join-Path $target 'artifacts')
}

$dump = Get-Item (Join-Path $target 'crosslab.dump')
[ordered]@{
    createdAt = (Get-Date).ToUniversalTime().ToString('o')
    project = $Project
    databaseBytes = $dump.Length
    databaseSha256 = (Get-FileHash $dump.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
    artifacts = -not $SkipArtifacts
} | ConvertTo-Json | Set-Content -Encoding utf8 (Join-Path $target 'manifest.json')
Write-Host "Backup written to $target"
Write-Host "The evidence encryption key is not in it. Keep that key separately."
