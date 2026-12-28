# Requires an interactive Windows desktop. Only the TrayTest build uses simulated input.
[CmdletBinding()]
param([switch]$NoRestore)

$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot '..\src\MonitorFlow.App'
$buildOptions = @('-c', 'TrayTest', '-p:Platform=x64', '-m:1')
if ($NoRestore) { $buildOptions += '--no-restore' }
dotnet build (Join-Path $project 'MonitorFlow.App.csproj') @buildOptions
if ($LASTEXITCODE -ne 0) { throw 'TrayTest build failed.' }

$outputDir = Join-Path $project 'bin\x64\TrayTest\net10.0-windows10.0.19041.0\win-x64'
$errorLog = Join-Path $outputDir 'tray-test-error.log'
if (Test-Path -LiteralPath $errorLog) { Remove-Item -LiteralPath $errorLog }
$process = Start-Process -FilePath (Join-Path $outputDir 'FrameShift.exe') -ArgumentList '--minimized' -WindowStyle Hidden -PassThru
try {
    if (!$process.WaitForExit(60000)) {
        $process.Kill()
        throw 'TrayTest timed out.'
    }
    if (Test-Path -LiteralPath $errorLog) { throw (Get-Content -LiteralPath $errorLog -Raw) }
    if ($process.ExitCode -ne 0) { throw "TrayTest exited early (code $($process.ExitCode))." }
    Write-Output 'PASS: cancel, timeout, reconnect, hold A to confirm, profile navigation, auto-switch disconnect, tray icon recovery, ES/EN banners, OSD styles and auto-close, hide, restore and exit.'
} finally {
    $process.Dispose()
}
