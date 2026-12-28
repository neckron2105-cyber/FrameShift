# Installs FrameShift, updates it while it is open, uninstalls it and checks nothing keeps pointing to it.
# CI only: it uses the real app id, so on a personal computer it would uninstall the user's own FrameShift.
[CmdletBinding()]
param([Parameter(Mandatory)][string]$SetupPath)

$ErrorActionPreference = 'Stop'
if ($env:GITHUB_ACTIONS -ne 'true') { throw 'This test uninstalls FrameShift. It only runs on a disposable CI runner.' }

$appDir = Join-Path $env:LOCALAPPDATA 'Programs\FrameShift'
$exe = Join-Path $appDir 'FrameShift.exe'
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'

function Invoke-Setup([string]$Path) {
    $process = Start-Process -FilePath $Path -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART' -Wait -PassThru
    if ($process.ExitCode -ne 0) { throw "$(Split-Path $Path -Leaf) failed (code $($process.ExitCode))." }
}
function Set-StartupTask([string]$Command) {
    Register-ScheduledTask -TaskName 'FrameShift' -Force -Action (New-ScheduledTaskAction -Execute $Command -Argument '--minimized') | Out-Null
}
function Test-StartupTask { [bool](Get-ScheduledTask -TaskName 'FrameShift' -ErrorAction SilentlyContinue) }
function Test-RunValue { [bool](Get-ItemProperty -Path $runKey -Name 'FrameShift' -ErrorAction SilentlyContinue) }
function Start-FrameShift([string]$Path) {
    $process = Start-Process -FilePath $Path -ArgumentList '--minimized' -PassThru
    Start-Sleep -Seconds 6
    if ($process.HasExited) { throw "$Path closed by itself (code $($process.ExitCode))." }
    $process
}
function Uninstall-App {
    Invoke-Setup (Join-Path $appDir 'unins000.exe')
    # The uninstaller finishes from a temporary copy of itself
    for ($i = 0; $i -lt 60 -and (Test-Path -LiteralPath $exe); $i++) { Start-Sleep -Milliseconds 500 }
    if (Test-Path -LiteralPath $exe) { throw 'FrameShift.exe is still there after uninstalling.' }
}

Invoke-Setup $SetupPath
if (!(Test-Path -LiteralPath $exe)) { throw 'FrameShift.exe was not installed.' }
if (!(Test-Path "$appDir\Microsoft.UI.Xaml\Assets\NoiseAsset*.png")) { throw 'The background of drop-down lists and tooltips was not installed.' }

# 1. Updating closes the open copy. Windows forces it after 30 seconds, so a shorter time means it closed by itself
$open = Start-FrameShift $exe
$clock = [Diagnostics.Stopwatch]::StartNew()
Invoke-Setup $SetupPath
if (!$open.HasExited) { throw 'The installer left the old copy open.' }
if ($clock.Elapsed.TotalSeconds -gt 25) { throw "Updating an open FrameShift took $([int]$clock.Elapsed.TotalSeconds) seconds." }
Write-Output "Updated an open copy in $([int]$clock.Elapsed.TotalSeconds) seconds."

# 2. Uninstalling closes the open copy and removes its startup entries
$open = Start-FrameShift $exe
Set-StartupTask $exe
if (!(Test-Path $runKey)) { New-Item -Path $runKey | Out-Null }
Set-ItemProperty -Path $runKey -Name 'FrameShift' -Value "`"$exe`" --minimized"
Uninstall-App
if (!$open.HasExited) { throw 'The uninstaller left FrameShift open.' }
if (Test-StartupTask) { throw 'The startup task survived the uninstall.' }
if (Test-RunValue) { throw 'The Run entry survived the uninstall.' }

# 3. A portable copy is left alone: it stays open and keeps its startup entry
Invoke-Setup $SetupPath
$portableDir = Join-Path $env:RUNNER_TEMP 'FrameShift-portable'
Copy-Item -LiteralPath $appDir -Destination $portableDir -Recurse
$portable = Start-FrameShift (Join-Path $portableDir 'FrameShift.exe')
Set-StartupTask (Join-Path $portableDir 'FrameShift.exe')
Uninstall-App
if ($portable.HasExited) { throw 'The uninstaller closed a portable copy.' }
if (!(Test-StartupTask)) { throw 'The uninstaller removed the startup task of a portable copy.' }
$portable.Kill()
Unregister-ScheduledTask -TaskName 'FrameShift' -Confirm:$false

Write-Output 'PASS: install, update and uninstall with FrameShift open, startup entries removed, portable copy left alone.'
