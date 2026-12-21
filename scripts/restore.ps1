<#
.SYNOPSIS
  Restores a backup made by backup.ps1 into a CrossLab Compose installation.

.DESCRIPTION
  Replaces the installation's database and evidence files with the backup's. The API and node agent are
  stopped during the restore and started again afterwards. The database schema in the backup may be older
  than the running version: the API applies pending migrations when it starts (forward only).
  Encrypted evidence needs the encryption key that was in use at the time of the backup.
  Requires -Force, because everything recorded since the backup is lost.

.EXAMPLE
  .\scripts\restore.ps1 -Backup backups/crosslab-20261221-020000 -Force
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$Backup,
    [string]$Project = 'crosslab',
    [string[]]$ComposeFiles = @('docker-compose.yml'),
    [string]$EnvFile,
    [switch]$Force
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
if (-not $Force) { throw "Restoring replaces all current data of project '$Project'. Run again with -Force to continue." }

$dump = Join-Path $Backup 'crosslab.dump'
$manifest = Get-Content (Join-Path $Backup 'manifest.json') -Raw | ConvertFrom-Json
if ((Get-FileHash $dump -Algorithm SHA256).Hash.ToLowerInvariant() -ne $manifest.databaseSha256) {
    throw "The database dump does not match its manifest. It may be damaged or incomplete."
}

$compose = @('compose', '-p', $Project) + ($ComposeFiles | ForEach-Object { '-f', $_ })
if ($EnvFile) { $compose += @('--env-file', $EnvFile) }
Write-Host "Stopping the API and node agent..."
Invoke-Docker @compose stop api node-agent

Write-Host "Restoring the database..."
Invoke-Docker @compose cp $dump postgres:/tmp/crosslab.dump
# Into a new database first: a damaged backup then leaves the current data as it is, and nothing newer than
# the backup, such as tables of a later version, stays behind.
Invoke-Docker @compose exec -T postgres dropdb -U crosslab --if-exists --force crosslab_restore
Invoke-Docker @compose exec -T postgres createdb -U crosslab crosslab_restore
Invoke-Docker @compose exec -T postgres pg_restore -U crosslab -d crosslab_restore --no-owner --exit-on-error /tmp/crosslab.dump
Invoke-Docker @compose exec -T postgres dropdb -U crosslab --force crosslab
Invoke-Docker @compose exec -T postgres psql -U crosslab -d postgres -q -c 'ALTER DATABASE crosslab_restore RENAME TO crosslab'
Invoke-Docker @compose exec -T postgres rm -f /tmp/crosslab.dump

Write-Host "Starting the API..."
Invoke-Docker @compose start api
$artifacts = Join-Path $Backup 'artifacts'
if (Test-Path $artifacts) {
    Write-Host "Restoring evidence files..."
    # The API's own container has no rights beyond its user's, not even for root. A short-lived one gets the two that this needs.
    $asRoot = @('run', '--rm', '--no-deps', '-T', '-u', '0', '--cap-add', 'CHOWN', '--cap-add', 'DAC_OVERRIDE', '--entrypoint', 'sh', 'api', '-c')
    Invoke-Docker @compose @asRoot 'find /var/lib/crosslab-artifacts -mindepth 1 -delete'
    Invoke-Docker @compose cp "$artifacts/." api:/var/lib/crosslab-artifacts
    Invoke-Docker @compose @asRoot 'chown -R $APP_UID /var/lib/crosslab-artifacts'
}

Invoke-Docker @compose start node-agent
Write-Host "Restore finished. Check the dashboard, then /health/ready."
