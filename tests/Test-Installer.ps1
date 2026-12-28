# Installs FrameShift, turns on its startup entry, uninstalls it and checks nothing keeps pointing to it.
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
function Uninstall-App {
    Invoke-Setup (Join-Path $appDir 'unins000.exe')
    # The uninstaller finishes from a temporary copy of itself
    for ($i = 0; $i -lt 60 -and (Test-Path -LiteralPath $exe); $i++) { Start-Sleep -Milliseconds 500 }
    if (Test-Path -LiteralPath $exe) { throw 'FrameShift.exe is still there after uninstalling.' }
}

# 1. Startup entries of the installed copy go away with it
Invoke-Setup $SetupPath
if (!(Test-Path -LiteralPath $exe)) { throw 'FrameShift.exe was not installed.' }
if (!(Test-Path "$appDir\Microsoft.UI.Xaml\Assets\NoiseAsset*.png")) { throw 'The background of drop-down lists and tooltips was not installed.' }
Set-StartupTask $exe
if (!(Test-Path $runKey)) { New-Item -Path $runKey | Out-Null }
Set-ItemProperty -Path $runKey -Name 'FrameShift' -Value "`"$exe`" --minimized"
Uninstall-App
if (Test-StartupTask) { throw 'The startup task survived the uninstall.' }
if (Test-RunValue) { throw 'The Run entry survived the uninstall.' }

# 2. The entry of a portable copy is left alone
Invoke-Setup $SetupPath
Set-StartupTask 'C:\Portable\FrameShift\app\FrameShift.exe'
Uninstall-App
if (!(Test-StartupTask)) { throw 'The uninstaller removed the startup task of a portable copy.' }
Unregister-ScheduledTask -TaskName 'FrameShift' -Confirm:$false

Write-Output 'PASS: install, uninstall, startup entries removed, portable startup kept.'
