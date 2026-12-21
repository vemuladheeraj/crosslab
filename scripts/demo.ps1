<#
.SYNOPSIS
Shows CrossLab's main features against the server that the crosslab command is signed in to.

.DESCRIPTION
Creates a key for the demo, one test run and a few sessions. Stops the sessions and revokes the key at the end, also after an
error. Deletes nothing. See docs/demo.md.

.EXAMPLE
./scripts/demo.ps1 -Avd pixel_8 -Pause
#>
[CmdletBinding()]
param(
    # An Android virtual device from "crosslab devices". Without it, the Android part is left out.
    [string] $Avd,
    [string] $Python = 'python',
    [string] $CrossLab = 'crosslab',
    [switch] $Pause
)

$ErrorActionPreference = 'Stop'
$root = Split-Path $PSScriptRoot -Parent
$evidence = Join-Path ([IO.Path]::GetTempPath()) "crosslab-demo-$(Get-Date -Format 'yyyyMMdd-HHmmss')"
New-Item -ItemType Directory $evidence | Out-Null
$sessions = @()
$key = $null
$run = $null
$variables = 'CROSSLAB_URL', 'CROSSLAB_API_KEY', 'CROSSLAB_AVD', 'CROSSLAB_APK'
$before = @{}
foreach ($name in $variables) { $before[$name] = [Environment]::GetEnvironmentVariable($name) }

function Step([string] $Title, [string] $Text) {
    if ($script:Pause -and $script:started) { Read-Host 'Enter to go on' | Out-Null }
    $script:started = $true
    Write-Host "`n== $Title" -ForegroundColor Cyan
    Write-Host $Text
}

# Judges by the exit code: Windows PowerShell takes messages on standard error for failures.
function Invoke-Lab([string[]] $Arguments) {
    $ErrorActionPreference = 'Continue'
    & $CrossLab @Arguments
    if ($LASTEXITCODE -ne 0) { throw "crosslab $($Arguments[0]) $($Arguments[1]) failed with exit code $LASTEXITCODE." }
}

function Get-Lab([string[]] $Arguments) { (Invoke-Lab ($Arguments + '--json')) -join "`n" | ConvertFrom-Json }

try {
    Step '1. Sign-in and nodes' 'Everything belongs to an organization. Nodes run the browsers and emulators.'
    Invoke-Lab @('whoami')
    Invoke-Lab @('nodes', 'list')
    # Shows what it finds. A finding, for example about a stopped stack in this folder, does not end the demo.
    try { Invoke-Lab @('doctor') } catch { Write-Host 'The demo goes on.' }
    $url = (Get-Lab @('config', 'show')).url.TrimEnd('/')
    $key = Get-Lab (@('keys', 'create', 'demo', '--days', '1') + ('sessions:view', 'sessions:create', 'sessions:control', 'runs:view', 'runs:write', 'nodes:view' | ForEach-Object { '--scope', $_ }))
    $env:CROSSLAB_URL = $url
    $env:CROSSLAB_API_KEY = $key.key
    $run = (Get-Lab @('runs', 'create', 'Demo', '--tag', 'demo')).id

    Step '2. A browser by hand' 'Each session gets a fresh, isolated browser.'
    $manual = Get-Lab @('sessions', 'create', 'chrome', '--mode', 'Manual', '--name', 'By hand', '--run', $run, '--timeout', '15', '--wait')
    $sessions += $manual.session.id
    Write-Host "Open it and use the browser: $url/#/sessions/$($manual.session.id)" -ForegroundColor Green

    Step '3. A Selenium test' 'crosslab exec starts Chrome, runs the test, imports its result and saves the evidence.'
    Push-Location (Join-Path $root 'samples/python')
    try {
        $report = Join-Path $evidence 'results.xml'
        Invoke-Lab @('exec', '--run', $run, '--results', $report, '--', $Python, '-m', 'pytest', '-q', '-W', 'ignore', '-p', 'no:cacheprovider', '--junitxml', $report)
    }
    finally { Pop-Location }
    $tested = @(Get-Lab @('sessions', 'list', '--run', $run)) | ForEach-Object { $_ } | Where-Object { $_.id -ne $manual.session.id } | Select-Object -First 1
    for ($i = 0; $i -lt 30 -and (Get-Lab @('sessions', 'show', $tested.id)).cleanupState -ne 'Done'; $i++) { Start-Sleep -Seconds 1 }
    Invoke-Lab @('artifacts', 'download', $tested.id, '--out', $evidence)

    Step '4. An AI agent' 'These are the MCP calls that an agent makes. Its key allows no more than this.'
    Push-Location $evidence
    try {
        & node (Join-Path $root 'samples/mcp-session/session.mjs')
        if ($LASTEXITCODE -ne 0) { throw 'The MCP sample failed.' }
    }
    finally { Pop-Location }

    if ($Avd) {
        Step '5. Android' "Boots $Avd, which can take minutes. Then touch the screen on the dashboard."
        Invoke-Lab @('devices', 'list')
        $device = Get-Lab @('sessions', 'create', 'android', '--avd', $Avd, '--name', 'Android by hand', '--run', $run, '--timeout', '20', '--wait')
        $sessions += $device.session.id
        Write-Host "Open it and touch the screen: $url/#/sessions/$($device.session.id)" -ForegroundColor Green
        if ($Pause) { Read-Host 'Enter to end it and run the Appium test' | Out-Null }
        Invoke-Lab @('sessions', 'stop', $device.session.id)
        for ($i = 0; $i -lt 60 -and (Get-Lab @('sessions', 'show', $device.session.id)).cleanupState -ne 'Done'; $i++) { Start-Sleep -Seconds 1 }
        $env:CROSSLAB_AVD = $Avd
        & $Python (Join-Path $root 'samples/appium-python/smoke.py')
        if ($LASTEXITCODE -ne 0) { throw 'The Appium sample failed.' }
    }

    Step '6. The run' 'Results, sessions and evidence stay together.'
    if ($Pause) { Read-Host 'Enter to stop the browser and close the run' | Out-Null }
    foreach ($id in $sessions) { Invoke-Lab @('sessions', 'stop', $id) | Out-Null }
    Invoke-Lab @('runs', 'complete', $run)
    Invoke-Lab @('runs', 'results', $run)
    Write-Host "`nOpen it: $url/#/runs/$run" -ForegroundColor Green
    Write-Host "Evidence: $evidence" -ForegroundColor Green
    $run = $null
}
finally {
    $ErrorActionPreference = 'Continue'
    if ($run) {
        foreach ($id in $sessions) { & $CrossLab sessions stop $id | Out-Null }
        & $CrossLab runs complete $run --status Aborted | Out-Null
    }

    # Back to the person's own sign-in, which may revoke the key.
    foreach ($name in $variables) { [Environment]::SetEnvironmentVariable($name, $before[$name]) }
    if ($key) { & $CrossLab keys revoke $key.apiKey.id | Out-Null }
}
