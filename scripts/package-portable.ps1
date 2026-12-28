[CmdletBinding()]
param(
    [string]$OutputDir = "dist",
    [string]$Version = "",
    [switch]$FrameworkDependent,
    [string]$DotnetExe = "dotnet",
    [switch]$NoRestore
)

$ErrorActionPreference = "Stop"

$repoRoot = Split-Path -Parent $PSScriptRoot
$resolvedOut = if ([IO.Path]::IsPathRooted($OutputDir)) { $OutputDir } else { Join-Path $repoRoot $OutputDir }
$appDir = Join-Path $resolvedOut "app"

if (Test-Path $resolvedOut) {
    Remove-Item -Recurse -Force $resolvedOut
}
New-Item -ItemType Directory -Force $appDir | Out-Null

$selfContainedValue = if ($FrameworkDependent) { "false" } else { "true" }
$csproj = Join-Path $repoRoot "src\MonitorFlow.App\MonitorFlow.App.csproj"
$publishArgs = @(
    "publish", $csproj,
    "-c", "Release",
    "-r", "win-x64",
    "-p:Platform=x64",
    "-p:SelfContained=$selfContainedValue",
    "-p:DebugType=none",
    "-p:DebugSymbols=false",
    "-m:1",
    "-nr:false",
    "-p:UseSharedCompilation=false",
    "-o", $appDir
)
if ($NoRestore) {
    $publishArgs += "--no-restore"
}
if (-not [string]::IsNullOrWhiteSpace($Version)) {
    $publishArgs += "-p:Version=$Version"
}

& $DotnetExe @publishArgs
if ($LASTEXITCODE -ne 0) {
    throw "dotnet publish failed with exit code $LASTEXITCODE."
}

# Remove debug symbol files and unused WindowsAppSDK localization folders so app\ stays lean
Get-ChildItem -Path $appDir -Filter *.pdb -File -Recurse -ErrorAction SilentlyContinue | Remove-Item -Force -ErrorAction SilentlyContinue

# Language folders only hold .mui files. Any other folder is needed at run time: without
# Microsoft.UI.Xaml\Assets, drop-down lists and tooltips have no background.
$keepLanguages = @("en-us", "en-GB", "es-ES", "es-MX")
Get-ChildItem -Path $appDir -Directory | Where-Object {
    $_.Name -notin $keepLanguages -and
    -not (Get-ChildItem -Path $_.FullName -File -Recurse | Where-Object Extension -ne ".mui")
} | ForEach-Object {
    Remove-Item -Recurse -Force $_.FullName -ErrorAction SilentlyContinue
}

# Clean standard portable root: launcher + licenses + app\ subfolder
Copy-Item (Join-Path $repoRoot "LICENSE") (Join-Path $resolvedOut "LICENSE") -Force
Copy-Item (Join-Path $repoRoot "THIRD_PARTY_NOTICES.md") (Join-Path $resolvedOut "THIRD_PARTY_NOTICES.md") -Force

$launcherCmd = "@echo off`r`nstart `"`" `"%~dp0app\FrameShift.exe`" %*`r`n"
[IO.File]::WriteAllText((Join-Path $resolvedOut "Start-FrameShift.cmd"), $launcherCmd, [Text.Encoding]::ASCII)

Write-Output "Packaged clean portable layout into: $resolvedOut"
Get-ChildItem -Path $resolvedOut | Select-Object Name, PSIsContainer
