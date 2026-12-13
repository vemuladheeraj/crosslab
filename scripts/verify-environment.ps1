<#
.SYNOPSIS
    Checks that a Windows machine has what CrossLab development needs.

.DESCRIPTION
    Read-only. Reports required tools (.NET 10 SDK, Node.js, Git, Docker) and optional ones
    (Java, Android SDK, WSL2, GitHub CLI), plus the virtualization facts that the Android Emulator
    and Docker Desktop depend on. Exit code is 1 if a required item is missing.

.EXAMPLE
    pwsh -File scripts/verify-environment.ps1
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Continue'

if ($PSVersionTable.PSEdition -eq 'Core' -and -not $IsWindows) {
    Write-Warning 'This script checks a Windows development machine. On Linux/macOS, install the .NET 10 SDK, Node.js 22+ and Docker, then follow the README.'
    exit 0
}
$results = [System.Collections.Generic.List[object]]::new()

function Add-Result([string]$Name, [string]$Status, [string]$Detail, [bool]$Required) {
    $results.Add([pscustomobject]@{ Check = $Name; Status = $Status; Detail = $Detail; Required = $Required })
}

function Test-Command([string]$Name, [string]$Command, [string[]]$Arguments, [bool]$Required, [scriptblock]$Validate) {
    $cmd = Get-Command $Command -ErrorAction SilentlyContinue
    if (-not $cmd) {
        Add-Result $Name 'MISSING' "'$Command' not found on PATH" $Required
        return
    }
    try {
        $output = (& $Command @Arguments 2>&1 | Out-String).Trim()
        $status = 'OK'
        if ($Validate -and -not (& $Validate $output)) { $status = 'CHECK' }
        $firstLine = ($output -split "`r?`n") | Where-Object { $_.Trim() -and $_ -notmatch '^Picked up' } | Select-Object -First 1
        Add-Result $Name $status $firstLine $Required
    }
    catch {
        Add-Result $Name 'ERROR' $_.Exception.Message $Required
    }
}

# Required
Test-Command '.NET 10 SDK' 'dotnet' @('--list-sdks') $true { param($o) $o -match '(^|\n)10\.' }
Test-Command 'Node.js 22+' 'node' @('--version') $true { param($o) [int]($o.TrimStart('v').Split('.')[0]) -ge 22 }
Test-Command 'npm' 'npm' @('--version') $true $null
Test-Command 'Git' 'git' @('--version') $true $null
Test-Command 'Docker CLI' 'docker' @('--version') $true $null

$dockerCmd = Get-Command docker -ErrorAction SilentlyContinue
if ($dockerCmd) {
    $serverOs = (& docker info --format '{{.OSType}}' 2>$null)
    if ($LASTEXITCODE -eq 0 -and $serverOs) {
        $status = if ($serverOs.Trim() -eq 'linux') { 'OK' } else { 'CHECK' }
        Add-Result 'Docker engine' $status "running, $($serverOs.Trim()) containers (CrossLab needs linux)" $true
    }
    else {
        Add-Result 'Docker engine' 'MISSING' 'Docker Desktop is not running' $true
    }
}

# Optional
Test-Command 'GitHub CLI' 'gh' @('--version') $false $null
Test-Command 'Java (for Android tooling)' 'java' @('-version') $false $null
Test-Command 'PostgreSQL client' 'psql' @('--version') $false $null

$sdk = $env:ANDROID_HOME
if (-not $sdk) { $sdk = $env:ANDROID_SDK_ROOT }
if (-not $sdk) { $sdk = Join-Path $env:LOCALAPPDATA 'Android\Sdk' }
if (Test-Path (Join-Path $sdk 'platform-tools\adb.exe')) {
    Add-Result 'Android SDK' 'OK' $sdk $false
    $emulator = Join-Path $sdk 'emulator\emulator.exe'
    if (Test-Path $emulator) {
        $accel = (& $emulator -accel-check 2>&1 | Out-String).Trim()
        $status = if ($accel -match 'is installed and usable|accel:\s*0') { 'OK' } else { 'CHECK' }
        Add-Result 'Emulator acceleration' $status (($accel -split "`r?`n") | Where-Object { $_ } | Select-Object -Last 1) $false
    }
    else {
        Add-Result 'Emulator acceleration' 'MISSING' 'Android Emulator package not installed' $false
    }
}
else {
    Add-Result 'Android SDK' 'MISSING' "adb not found under $sdk (set ANDROID_HOME)" $false
}

$wsl = Get-Command wsl -ErrorAction SilentlyContinue
if ($wsl) {
    $status = (& wsl --status 2>&1 | Out-String) -replace "`0", ''
    $ok = $status -match 'Default Version:\s*2|Default Version: 2|WSL version'
    Add-Result 'WSL2' ($(if ($ok) { 'OK' } else { 'CHECK' })) ((($status -split "`r?`n") | Where-Object { $_.Trim() } | Select-Object -First 1)) $false
}
else {
    Add-Result 'WSL2' 'MISSING' 'wsl.exe not found' $false
}

# Virtualization. When Hyper-V / VBS is active, Win32_Processor often reports
# VirtualizationFirmwareEnabled=False even though virtualization works; the hypervisor flag is what matters then.
try {
    $cs = Get-CimInstance Win32_ComputerSystem
    $cpu = Get-CimInstance Win32_Processor | Select-Object -First 1
    if ($cs.HypervisorPresent) {
        Add-Result 'Hypervisor' 'OK' 'Windows hypervisor is running (firmware virtualization is enabled)' $false
    }
    elseif ($cpu.VirtualizationFirmwareEnabled) {
        Add-Result 'Hypervisor' 'CHECK' 'VT-x enabled in firmware but no hypervisor running; enable Windows Hypervisor Platform' $false
    }
    else {
        Add-Result 'Hypervisor' 'MISSING' 'Enable Intel VT-x / virtualization in BIOS/UEFI' $false
    }

    $features = 'Microsoft-Hyper-V-Hypervisor', 'HypervisorPlatform', 'VirtualMachinePlatform', 'Microsoft-Windows-Subsystem-Linux'
    foreach ($f in $features) {
        $state = (Get-WindowsOptionalFeature -Online -FeatureName $f -ErrorAction SilentlyContinue).State
        if (-not $state) { $state = 'unknown (run as Administrator, or not available on this edition)' }
        $status = if ($state -eq 'Enabled') { 'OK' } elseif ($f -eq 'Microsoft-Hyper-V-Hypervisor') { 'INFO' } else { 'CHECK' }
        Add-Result "Feature: $f" $status $state $false
    }
}
catch {
    Add-Result 'Virtualization' 'ERROR' $_.Exception.Message $false
}

$memGb = [math]::Round((Get-CimInstance Win32_ComputerSystem).TotalPhysicalMemory / 1GB, 1)
Add-Result 'Memory' ($(if ($memGb -ge 16) { 'OK' } else { 'CHECK' })) "$memGb GB (16 GB+ recommended for emulators)" $false

$results | Format-Table -AutoSize -Wrap Check, Status, Detail | Out-String -Width 160 | Write-Host

$missingRequired = $results | Where-Object { $_.Required -and $_.Status -ne 'OK' }
if ($missingRequired) {
    Write-Host "`nRequired items need attention: $($missingRequired.Check -join ', ')" -ForegroundColor Yellow
    exit 1
}
Write-Host "`nAll required tools found. Optional items marked CHECK/MISSING matter for later phases (Android, WSL2)." -ForegroundColor Green
exit 0
