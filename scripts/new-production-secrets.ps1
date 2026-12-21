<#
.SYNOPSIS
  Creates the secret files the production Compose overlay reads (deploy/secrets/, git-ignored).
  Existing files are kept, so running it again never changes a password in use.
#>
[CmdletBinding()]
param([string]$Directory)

$ErrorActionPreference = 'Stop'
# Not a parameter default: Windows PowerShell 5.1 leaves $PSScriptRoot empty there, which put the files elsewhere.
if (-not $Directory) { $Directory = [IO.Path]::GetFullPath([IO.Path]::Combine($PSScriptRoot, '..', 'deploy', 'secrets')) }
New-Item -ItemType Directory -Force -Path $Directory | Out-Null
# PowerShell 7 on Linux or macOS: only the owner may enter the folder. The files themselves stay readable,
# because the API's container mounts them and runs as another user.
if ((Get-Variable IsWindows -ErrorAction SilentlyContinue) -and -not $IsWindows) { chmod 700 $Directory }

function New-Secret {
    $bytes = New-Object byte[] 32
    [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($bytes)
    ([BitConverter]::ToString($bytes) -replace '-', '').ToLowerInvariant()
}

function Set-SecretFile([string]$Name, [string]$Value) {
    $path = Join-Path $Directory $Name
    if (Test-Path $path) { Write-Host "kept     $Name"; return }
    [IO.File]::WriteAllText($path, $Value)
    Write-Host "created  $Name"
}

Set-SecretFile 'postgres_password' (New-Secret)
$password = [IO.File]::ReadAllText((Join-Path $Directory 'postgres_password')).Trim()
Set-SecretFile 'connection_string' "Host=postgres;Port=5432;Database=crosslab;Username=crosslab;Password=$password"
Set-SecretFile 'registration_token' (New-Secret)
Set-SecretFile 'setup_token' (New-Secret)
Set-SecretFile 'metrics_token' (New-Secret)

# The id in front of the key is stored in every encrypted file, so a later key can take over from this one.
$key = New-Object byte[] 32
[Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($key)
Set-SecretFile 'artifact_key' "$((Get-Date).ToUniversalTime().ToString('yyyyMMdd')):$([Convert]::ToBase64String($key))"

Write-Host "Secrets are in $Directory. The setup token is needed once, for the first account."
Write-Host "Keep a copy of artifact_key somewhere safe, apart from the backups: without it the evidence files cannot be read."

